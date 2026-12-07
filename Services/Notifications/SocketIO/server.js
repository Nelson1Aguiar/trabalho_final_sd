import { createLogger } from "./logging.js";
import { createServer } from "node:http";
import { readFileSync } from "node:fs";
import { setTimeout as delay } from "node:timers/promises";
import amqp from "amqplib";
import { Server } from "socket.io";
import { jwtVerify } from "jose";

const settings = JSON.parse(
  readFileSync(new URL("./settings.json", import.meta.url), "utf8"),
);
const log = createLogger(settings.Observability);
async function stop(level, message, exitCode, error) {
  const deadline = setTimeout(() => process.exit(exitCode), 4000);
  await log(level, message, error);
  clearTimeout(deadline);
  process.exit(exitCode);
}

process.once("uncaughtException", (error) => void stop("critical", "Uncaught process exception", 1, error));
process.once("SIGTERM", () => void stop("info", "Socket service stopping", 0));
const broker = {
  Host: process.env.RabbitMQ__Host ?? settings.RabbitMQ.Host,
  Port: Number(process.env.RabbitMQ__Port ?? settings.RabbitMQ.Port),
  Username: process.env.RabbitMQ__Username ?? settings.RabbitMQ.Username,
  Password: process.env.RabbitMQ__Password ?? settings.RabbitMQ.Password,
};
const signingKey = new TextEncoder().encode(process.env.Jwt__SigningKey ?? settings.Jwt.SigningKey);
if (signingKey.length < 32) throw new Error("Configure a JWT signing key of at least 32 bytes.");
const origins = (process.env.FrontendOrigins ?? settings.FrontendOrigins).split(",").map(origin => origin.trim());
const http = createServer((_, res) => res.writeHead(404).end());
const io = new Server(http, {
  transports: ["websocket"],
  allowRequest: (request, done) => done(null, !request.headers.origin || origins.includes(request.headers.origin)),
});

io.use(async (socket, next) => {
  try {
    const { payload } = await jwtVerify(socket.handshake.auth.token, signingKey, {
      algorithms: ["HS256"], issuer: "queue", audience: "platform", requiredClaims: ["sub", "exp"],
    });
    socket.data.userId = payload.sub;
    socket.data.expiresAt = payload.exp * 1000;
    next();
  } catch {
    log("warn", "Socket session validation rejected");
    next(new Error("Invalid session."));
  }
});
io.on("connection", (socket) => {
  log("info", "Socket connected");
  socket.join(socket.data.userId);
  const expiryTimer = setTimeout(
    () => socket.disconnect(true),
    Math.max(0, socket.data.expiresAt - Date.now()),
  );
  socket.once("disconnect", () => clearTimeout(expiryTimer));
});

async function dispatchNotices() {
  for (;;) {
    let connection;
    try {
      connection = await amqp.connect({
        hostname: broker.Host,
        port: broker.Port,
        username: broker.Username,
        password: broker.Password,
        heartbeat: 15,
      });
      const connectionClosed = new Promise((resolve) => connection.once("close", resolve));
      connection.on("error", (error) => log("error", "Broker connection failed", error));
      const channel = await connection.createChannel();
      channel.on("error", (error) => log("error", "Notification channel failed", error));
      const channelClosed = new Promise((resolve) => channel.once("close", resolve));
      await channel.assertExchange("platform.notices", "fanout", { durable: true });
      const { queue } = await channel.assertQueue("", { exclusive: true });
      await channel.bindQueue(queue, "platform.notices", "");
      await channel.consume(queue, (message) => {
        if (!message) return;
        const event = JSON.parse(message.content.toString());
        io.emit("queue.updated", { queueId: event.queueId });
        for (const notice of event.notices) {
          io.to(notice.userId).emit("notice", {
            id: event.id,
            text: notice.text,
            occurredAt: event.occurredAt,
          });
        }
        log("info", "Queue update broadcast" + (/^[a-f0-9-]{36}$/i.test(event.id) ? " for event " + event.id : ""));
        channel.ack(message);
      });
      io.emit("sync");
      await Promise.race([connectionClosed, channelClosed]);
    } catch (error) {
      log("warn", "Notification delivery interrupted; reconnecting", error);
    } finally {
      await connection?.close().catch(() => {});
    }
    await delay(2000);
  }
}

http.listen(8080, () => log("info", "Notification sockets listening"));
void dispatchNotices();
