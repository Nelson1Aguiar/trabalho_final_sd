import { acesso, painel, minhasSenhas, balcao, relatorios, gestao, perfil } from "./telas.js";

const conteudo = document.querySelector("#conteudo");
const sair = document.querySelector("#sair");
const avisos = document.querySelector("#avisos");
let token = sessionStorage.getItem("vez.token");
let usuario;
let socket;
let cadastro = false;
let aba = "inicio";
let filaId,
  guicheId,
  filtro = "";
let versao = 0;
let ultimaTela = "";
let agendado;
const recebidos = new Set();

function informar(texto, erro = false) {
  const aviso = document.createElement("p");
  aviso.textContent = texto;
  aviso.className = erro ? "erro" : "sucesso";
  avisos.append(aviso);
  setTimeout(() => aviso.remove(), 7000);
}

async function api(caminho, metodo = "GET", dados) {
  const resposta = await fetch("/api/" + caminho, {
    method: metodo,
    headers: {
      "content-type": "application/json",
      ...(token ? { authorization: `Bearer ${token}` } : {}),
    },
    body: dados === undefined ? undefined : JSON.stringify(dados),
  });
  if (resposta.status === 401) {
    if (token) encerrar();
    throw new Error(
      caminho === "usuarios/login"
        ? "E-mail ou senha incorretos."
        : "Entre novamente para continuar.",
    );
  }
  const valor = await resposta.json().catch(() => null);
  if (!resposta.ok) throw new Error(valor?.erro ?? "Não foi possível concluir a operação.");
  return valor;
}

function encerrar() {
  socket?.disconnect();
  sessionStorage.removeItem("vez.token");
  token = usuario = null;
  recebidos.clear();
  avisos.replaceChildren();
  versao++;
  sair.hidden = true;
  cadastro = false;
  conteudo.innerHTML = acesso(false);
}

function agendar() {
  if (!usuario || !["inicio", "guiche", "relatorios"].includes(aba) || agendado) return;
  agendado = setTimeout(() => {
    agendado = null;
    atualizar().catch((e) => informar(e.message, true));
  }, 120);
}

function iniciarSessao(sessao) {
  token = sessao.token;
  usuario = sessao.usuario;
  sessionStorage.setItem("vez.token", token);
  conectar();
  abrir();
}

function conectar() {
  socket?.disconnect();
  socket = window.io({ auth: { token }, transports: ["websocket"] });
  for (const evento of ["connect", "sincronizar", "fila.atualizada"]) socket.on(evento, agendar);
  socket.on("aviso", (aviso) => {
    if (recebidos.has(aviso.id)) return;
    recebidos.add(aviso.id);
    if (recebidos.size > 200) recebidos.delete(recebidos.values().next().value);
    informar(aviso.texto);
  });
}

function abrir() {
  if (!usuario) {
    conteudo.innerHTML = acesso(cadastro);
    return;
  }
  const permitidas = ["inicio", "perfil"];
  if (usuario.papel !== "cliente") permitidas.push("guiche", "relatorios");
  if (usuario.papel === "gestor") permitidas.push("gestao");
  const destino = location.hash.slice(1);
  aba = permitidas.includes(destino) ? destino : "inicio";
  sair.hidden = false;
  ultimaTela = "";
  conteudo.innerHTML = painel(usuario, aba);
  atualizar().catch((e) => informar(e.message, true));
}

async function atualizar() {
  if (!usuario) return;
  const leitura = ++versao;
  const area = document.querySelector("#area");
  let html;
  if (aba === "inicio") {
    const [filas, senhas, historico] = await Promise.all([
      api("filas"),
      api("filas/minhas-senhas"),
      api("atendimentos"),
    ]);
    html = minhasSenhas(filas, senhas, historico);
  } else if (aba === "guiche") {
    const [filas, guiches, historico] = await Promise.all([
      api("filas"),
      api("atendimentos/guiches"),
      api("atendimentos"),
    ]);
    if (leitura !== versao) return;
    filaId ??= filas[0]?.id;
    guicheId ??= guiches[0]?.id;
    const espera = filaId ? await api(`filas/${filaId}/espera`) : [];
    if (leitura !== versao) return;
    html = balcao(filas, guiches, filaId, guicheId, espera, historico, usuario.id);
  } else if (aba === "relatorios") {
    const [filas, dados] = await Promise.all([
      api("filas"),
      api("relatorios" + (filtro ? "?filaId=" + filtro : "")),
    ]);
    html = relatorios(filas, filtro, dados);
  } else if (aba === "gestao") {
    html = gestao(await api("filas"));
  } else {
    html = perfil(usuario);
  }
  if (leitura !== versao || !area.isConnected) return;
  if (ultimaTela !== html) {
    area.innerHTML = html;
    ultimaTela = html;
  }
  area.setAttribute("aria-busy", "false");
}

async function enviar(form) {
  const dados = Object.fromEntries(new FormData(form));
  if (form.id === "acesso") {
    if (cadastro) await api("usuarios", "POST", dados);
    const sessao = await api("usuarios/login", "POST", { email: dados.email, senha: dados.senha });
    iniciarSessao(sessao);
    return;
  }
  if (form.id === "perfil") {
    iniciarSessao(await api("usuarios/me", "PUT", dados));
  } else {
    const destinos = {
      "nova-fila": ["filas", "POST"],
      "novo-guiche": ["atendimentos/guiches", "POST"],
      atendente: ["usuarios/atendentes", "POST"],
      renomear: [`filas/${dados.id}`, "PUT"],
    };
    const [caminho, metodo] = destinos[form.id];
    await api(caminho, metodo, dados);
    form.reset();
    await atualizar();
  }
  informar("Alterações salvas.");
}

async function acionar(botao) {
  if (botao.dataset.acao === "alternar") {
    cadastro = !cadastro;
    abrir();
    return;
  }
  if (botao.dataset.emitir) {
    await api(`filas/${botao.dataset.emitir}/senhas`, "POST");
  } else if (botao.dataset.acao === "chamar") {
    await api("atendimentos/chamadas", "POST", {
      operacaoId: crypto.randomUUID(),
      filaId,
      guicheId,
    });
  } else if (botao.dataset.concluir) {
    await api(`atendimentos/${botao.dataset.concluir}/conclusao`, "POST");
  }
  await atualizar();
}

async function enquantoEnvia(botao, executar) {
  botao.disabled = true;
  try {
    await executar();
  } catch (erro) {
    informar(erro.message, true);
  } finally {
    if (botao.isConnected) botao.disabled = false;
  }
}

conteudo.addEventListener("submit", (evento) => {
  evento.preventDefault();
  const form = evento.target;
  enquantoEnvia(form.querySelector("button"), () => enviar(form));
});
conteudo.addEventListener("click", (evento) => {
  const botao = evento.target.closest(
    "button[data-acao],button[data-emitir],button[data-concluir]",
  );
  if (botao) enquantoEnvia(botao, () => acionar(botao));
});
conteudo.addEventListener("change", (evento) => {
  const { id, value } = evento.target;
  if (id === "fila") filaId = value;
  else if (id === "guiche") guicheId = value;
  else if (id === "filtro") filtro = value;
  else return;
  atualizar().catch((e) => informar(e.message, true));
});
sair.addEventListener("click", encerrar);
window.addEventListener("hashchange", abrir);
setInterval(() => {
  if (!document.hidden) agendar();
}, 15000);
if (token) {
  try {
    usuario = await api("usuarios/me");
    conectar();
  } catch (erro) {
    encerrar();
    informar(erro.message, true);
  }
}
abrir();
