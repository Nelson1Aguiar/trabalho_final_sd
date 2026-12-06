import assert from "node:assert/strict";
import { randomInt, randomUUID } from "node:crypto";
import { setTimeout as esperar } from "node:timers/promises";
import test from "node:test";
import { io } from "socket.io-client";

const base = process.env.BASE_URL ?? "http://127.0.0.1:8080";
const senha = "Teste-integrado-2026";
const sufixo = randomUUID().slice(0, 8);

async function pedir(caminho, { token, metodo = "GET", dados, status = 200 } = {}) {
  const resposta = await fetch(base + "/api/" + caminho, {
    method: metodo,
    headers: {
      "content-type": "application/json",
      ...(token && { authorization: "Bearer " + token }),
    },
    body: dados && JSON.stringify(dados),
    signal: AbortSignal.timeout(15000),
  });
  const corpo = await resposta.text();
  assert.equal(resposta.status, status, metodo + " " + caminho + " " + corpo.slice(0, 500));
  return corpo ? JSON.parse(corpo) : null;
}

async function login(email, password) {
  const { token } = await pedir("usuarios/login", {
    metodo: "POST",
    dados: { email, senha: password },
  });
  return token;
}

async function conta(nome, gestor) {
  const email = nome + "-" + sufixo + "@teste.local";
  await pedir(gestor ? "usuarios/atendentes" : "usuarios", {
    metodo: "POST",
    token: gestor,
    dados: { nome, email, senha },
    status: 201,
  });
  return login(email, senha);
}

async function ate(consultar, pronto) {
  const fim = Date.now() + 15000;
  do {
    const valor = await consultar();
    if (pronto(valor)) return valor;
    await esperar(150);
  } while (Date.now() < fim);
  assert.fail("A condição esperada não ocorreu dentro de 15 segundos.");
}

async function acompanhar(t, token) {
  const socket = io(base, {
    auth: { token },
    transports: ["websocket"],
    reconnection: false,
    autoConnect: false,
  });
  t.after(() => socket.close());
  const avisos = [];
  socket.on("aviso", (aviso) => avisos.push(aviso.texto));
  await new Promise((resolve, reject) => {
    socket.once("connect", resolve);
    socket.once("connect_error", reject);
    socket.connect();
  });
  return avisos;
}

test(
  "FIFO, concorrência entre guichês, avisos privados e indicadores",
  { timeout: 60000 },
  async (t) => {
    const gestor = await login(
      process.env.ADMIN_EMAIL ?? "gestao@fila.local",
      process.env.ADMIN_PASSWORD ?? "Gestao-local-2026",
    );
    const [ana, bia, luiz, caio] = await Promise.all([
      conta("Ana"),
      conta("Bia"),
      conta("Luiz", gestor),
      conta("Caio", gestor),
    ]);
    const [avisosAna, avisosBia] = await Promise.all([acompanhar(t, ana), acompanhar(t, bia)]);
    const prefixo = Array.from({ length: 5 }, () => String.fromCharCode(65 + randomInt(26))).join(
      "",
    );
    const { id: filaId } = await pedir("filas", {
      token: gestor,
      metodo: "POST",
      dados: { nome: "Teste " + sufixo, prefixo },
      status: 201,
    });
    async function novoGuiche(nome) {
      const { id } = await pedir("atendimentos/guiches", {
        token: gestor,
        metodo: "POST",
        dados: { nome: nome + " " + sufixo },
        status: 201,
      });
      return id;
    }
    const [g1, g2] = await Promise.all([novoGuiche("Mesa A"), novoGuiche("Mesa B")]);
    const emitir = (token, status = 201) =>
      pedir(`filas/${filaId}/senhas`, { token, metodo: "POST", status });
    const chamar = (token, pedido, status = 200) =>
      pedir("atendimentos/chamadas", { token, metodo: "POST", dados: pedido, status });
    const concluir = (token, id, status = 200) =>
      pedir(`atendimentos/${id}/conclusao`, { token, metodo: "POST", status });

    await pedir("relatorios", { token: ana, status: 403 });
    await pedir("atendimentos/guiches", { status: 401 });
    const a = await emitir(ana);
    assert.equal((await emitir(ana, 200)).id, a.id);
    await emitir(bia);
    assert.equal((await pedir("filas/minhas-senhas", { token: bia }))[0].posicao, 2);

    const primeira = { filaId, guicheId: g1, operacaoId: randomUUID() };
    const [aberto, repetido] = await Promise.all([chamar(luiz, primeira), chamar(luiz, primeira)]);
    assert.equal(aberto.senhaId, a.id);
    assert.equal(repetido.id, aberto.id);
    await chamar(caio, { filaId, guicheId: g1, operacaoId: randomUUID() }, 409);
    await ate(
      () => avisosAna,
      (lista) => lista.some((texto) => texto.includes("dirija-se")),
    );
    await ate(
      () => avisosBia,
      (lista) => lista.some((texto) => texto.includes("próxima")),
    );
    assert.ok(!avisosBia.some((texto) => texto.includes(a.codigo)));
    assert.equal((await pedir("filas/minhas-senhas", { token: bia }))[0].posicao, 1);
    await concluir(caio, aberto.id, 404);
    await concluir(luiz, aberto.id);
    await concluir(luiz, aberto.id);
    const terceira = await emitir(ana);
    const dupla = await Promise.all([
      chamar(luiz, { filaId, guicheId: g1, operacaoId: randomUUID() }),
      chamar(caio, { filaId, guicheId: g2, operacaoId: randomUUID() }),
    ]);
    assert.equal(new Set(dupla.map((a) => a.senhaId)).size, 2);
    assert.ok(dupla.some((a) => a.senhaId === terceira.id));
    await Promise.all([concluir(luiz, dupla[0].id), concluir(caio, dupla[1].id)]);
    await chamar(luiz, { filaId, guicheId: g1, operacaoId: randomUUID() }, 409);

    const resultado = await ate(
      () => pedir("relatorios?filaId=" + filaId, { token: gestor }),
      (r) => r.totais.concluidas === 3 && r.totais.chamadas === 3 && r.totais.emitidas === 3,
    );
    assert.ok(resultado.totais.esperaMediaSegundos >= 0);
    assert.deepEqual(
      resultado.equipe.map((p) => p.concluidas),
      [2, 1],
    );
    const historico = await pedir("atendimentos", { token: bia });
    assert.equal(historico.length, 1);
    assert.equal(historico[0].estado, "concluido");
  },
);
