import { createServer } from "node:http";
import { fileURLToPath } from "node:url";
import { setTimeout as esperar } from "node:timers/promises";
import amqp from "amqplib";
import express from "express";
import { Server } from "socket.io";

const app = express();
const http = createServer(app);
const io = new Server(http, { transports: ["websocket"] });
const usuariosUrl = process.env.USUARIOS_URL ?? "http://usuarios:8080";

app.disable("x-powered-by");
app.use(express.static(fileURLToPath(new URL("./public", import.meta.url))));

io.use(async (socket, proxima) => {
  try {
    const token = socket.handshake.auth.token;
    const resposta = await fetch(usuariosUrl + "/api/usuarios/me", {
      headers: { authorization: `Bearer ${token}` },
      signal: AbortSignal.timeout(5000),
    });
    if (!resposta.ok) return proxima(new Error("Sessão inválida."));
    const usuario = await resposta.json();
    socket.data.usuarioId = usuario.id;
    socket.data.expira = JSON.parse(Buffer.from(token.split(".")[1], "base64url")).exp * 1000;
    proxima();
  } catch {
    proxima(new Error("Não foi possível validar a sessão."));
  }
});
io.on("connection", (socket) => {
  socket.join(socket.data.usuarioId);
  const fim = setTimeout(
    () => socket.disconnect(true),
    Math.max(0, socket.data.expira - Date.now()),
  );
  socket.once("disconnect", () => clearTimeout(fim));
});

async function distribuirAvisos() {
  for (;;) {
    let conexao;
    try {
      conexao = await amqp.connect({
        hostname: process.env.RABBITMQ_HOST ?? "rabbitmq",
        username: process.env.RABBITMQ_USER ?? "plataforma",
        password: process.env.RABBITMQ_PASSWORD,
        heartbeat: 15,
      });
      const encerrada = new Promise((resolve) => conexao.once("close", resolve));
      conexao.on("error", (erro) => console.error("RabbitMQ:", erro.message));
      const canal = await conexao.createChannel();
      canal.on("error", (erro) => console.error("Canal de avisos:", erro.message));
      const canalFechado = new Promise((resolve) => canal.once("close", resolve));
      await canal.assertExchange("plataforma.avisos", "fanout", { durable: true });
      const { queue } = await canal.assertQueue("", { exclusive: true });
      await canal.bindQueue(queue, "plataforma.avisos", "");
      await canal.consume(queue, (mensagem) => {
        if (!mensagem) return;
        const evento = JSON.parse(mensagem.content.toString());
        io.emit("fila.atualizada", { filaId: evento.filaId });
        for (const aviso of evento.avisos) {
          io.to(aviso.usuarioId).emit("aviso", {
            id: evento.id,
            texto: aviso.texto,
            em: evento.em,
          });
        }
        canal.ack(mensagem);
      });
      io.emit("sincronizar");
      await Promise.race([encerrada, canalFechado]);
    } catch (erro) {
      console.error("Distribuição de avisos:", erro.message);
    } finally {
      await conexao?.close().catch(() => {});
    }
    await esperar(2000);
  }
}

http.listen(8080, "0.0.0.0", () => console.log("Frontend disponível na porta 8080."));
void distribuirAvisos();
