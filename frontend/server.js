import { createServer } from "node:http";
import { fileURLToPath } from "node:url";
import { setTimeout as delay } from "node:timers/promises";
import amqp from "amqplib";
import express from "express";
import { Server } from "socket.io";

const app = express();
const http = createServer(app);
const io = new Server(http, { transports: ["websocket"] });
const usersUrl = process.env.USERS_URL ?? "http://users:8080";

app.disable("x-powered-by");
app.use(express.static(fileURLToPath(new URL("./public", import.meta.url))));

io.use(async (socket, next) => {
  try {
    const token = socket.handshake.auth.token;
    const response = await fetch(usersUrl + "/api/users/me", {
      headers: { authorization: `Bearer ${token}` },
      signal: AbortSignal.timeout(5000),
    });
    if (!response.ok) return next(new Error("Invalid session."));
    const user = await response.json();
    socket.data.userId = user.id;
    socket.data.expiresAt = JSON.parse(Buffer.from(token.split(".")[1], "base64url")).exp * 1000;
    next();
  } catch {
    next(new Error("Unable to validate the session."));
  }
});
io.on("connection", (socket) => {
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
        hostname: process.env.RABBITMQ_HOST ?? "rabbitmq",
        username: process.env.RABBITMQ_USER ?? "platform",
        password: process.env.RABBITMQ_PASSWORD,
        heartbeat: 15,
      });
      const connectionClosed = new Promise((resolve) => connection.once("close", resolve));
      connection.on("error", (error) => console.error("RabbitMQ:", error.message));
      const channel = await connection.createChannel();
      channel.on("error", (error) => console.error("Notification channel:", error.message));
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
        channel.ack(message);
      });
      io.emit("sync");
      await Promise.race([connectionClosed, channelClosed]);
    } catch (error) {
      console.error("Notification delivery:", error.message);
    } finally {
      await connection?.close().catch(() => {});
    }
    await delay(2000);
  }
}

http.listen(8080, "0.0.0.0", () => console.log("Frontend listening on port 8080."));
void dispatchNotices();
