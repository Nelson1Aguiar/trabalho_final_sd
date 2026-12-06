export function escapar(valor) {
  return String(valor ?? "").replace(
    /[&<>"']/g,
    (letra) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[letra],
  );
}

const hora = (data) =>
  new Date(data).toLocaleTimeString("pt-BR", { hour: "2-digit", minute: "2-digit" });
const dataHora = (data) =>
  new Date(data).toLocaleString("pt-BR", { dateStyle: "short", timeStyle: "short" });
const vazio = (texto) => `<p class="vazio">${texto}</p>`;

export function acesso(cadastro) {
  return `<div class="acesso">
    <section class="capa">
      <h1>Sua vez de ser<br><em>atendido.</em></h1>
      <p>Retire sua senha e acompanhe a fila até a chamada no guichê.</p>
      <div class="bilhete" aria-hidden="true"><div class="canhoto">VEZ</div><div class="papel">
        <span>Senha de atendimento</span><strong>A–001</strong><i class="barras"></i></div></div>
    </section>
    <section class="form-acesso"><h2>${cadastro ? "Criar conta" : "Entrar"}</h2>
      <form id="acesso">
        ${cadastro ? '<label>Nome<input name="nome" autocomplete="name" minlength="2" maxlength="80" required></label>' : ""}
        <label>E-mail<input name="email" type="email" autocomplete="username" maxlength="254" required></label>
        <label>Senha<input name="senha" type="password" autocomplete="${cadastro ? "new-password" : "current-password"}"
          ${cadastro ? 'minlength="8" placeholder="Pelo menos 8 caracteres"' : ""} maxlength="128" required></label>
        <button>${cadastro ? "Criar conta e entrar" : "Acessar plataforma"} <span aria-hidden="true">→</span></button>
      </form><p class="alternar">${cadastro ? "Já tem conta?" : "Primeiro acesso?"}
        <button class="link" data-acao="alternar">${cadastro ? "Entrar" : "Criar conta"}</button></p>
    </section></div>`;
}

export function painel(usuario, aba) {
  const abas = [
    ["inicio", "Minhas senhas"],
    ["perfil", "Perfil"],
  ];
  if (usuario.papel !== "cliente")
    abas.splice(1, 0, ["guiche", "Guichê"], ["relatorios", "Relatórios"]);
  if (usuario.papel === "gestor") abas.splice(-1, 0, ["gestao", "Gestão"]);
  return `<div class="cabecalho"><div><p class="rotulo">Atendimento</p><h1>${escapar(abas.find((a) => a[0] === aba)?.[1])}</h1></div>
    <span class="identidade">${escapar(usuario.nome)}</span></div>
    <nav aria-label="Área de trabalho">${abas
      .map(
        ([id, nome]) => `<a href="#${id}" ${aba === id ? 'aria-current="page"' : ""}>${nome}</a>`,
      )
      .join("")}</nav>
    <div id="area" aria-busy="true"><p>Carregando…</p></div>`;
}

export function minhasSenhas(filas, senhas, atendimentos) {
  const estados = new Map(atendimentos.map((a) => [a.senhaId, a.estado]));
  function situacao(senha) {
    if (senha.posicao != null) return `${senha.posicao}ª posição`;
    return estados.get(senha.id) === "concluido" ? "Concluída" : "Chamada";
  }
  return `<div class="colunas"><section><h2>Filas disponíveis</h2>
    ${filas
      .map(
        (f) => `<article class="linha"><div><h3>${escapar(f.nome)}</h3>
      <p>${f.aguardando} aguardando</p></div><button data-emitir="${f.id}"
      ${senhas.some((s) => s.filaId === f.id && s.posicao != null) ? "disabled" : ""}>Retirar senha</button></article>`,
      )
      .join("")}
    </section><section><h2>Suas senhas</h2>
    ${
      senhas.length
        ? senhas
            .map(
              (
                s,
              ) => `<article class="ticket"><div class="ticket-topo"><span>${escapar(s.fila)}</span>
      <span class="estado">${situacao(s)}</span></div><strong>${escapar(s.codigo)}</strong>
      <p>${s.chamadaEm ? `${escapar(s.guiche)} · Chamada às ${hora(s.chamadaEm)}` : "Aguarde a chamada"}
        · ${dataHora(s.emitidaEm)}</p></article>`,
            )
            .join("")
        : vazio("Você ainda não retirou uma senha.")
    }</section></div>`;
}

export function opcoes(itens, selecionado) {
  return itens
    .map(
      (i) =>
        `<option value="${i.id}" ${i.id === selecionado ? "selected" : ""}>${escapar(i.nome)}</option>`,
    )
    .join("");
}

export function balcao(filas, guiches, filaId, guicheId, espera, historico, usuarioId) {
  const atual = historico.find(
    (a) => a.atendenteId === usuarioId && ["aberto", "pendente"].includes(a.estado),
  );
  const guiche = guiches.find((g) => g.id === guicheId);
  return `<div class="colunas"><section><h2>Chamada de senhas</h2><div class="cartao">
    <label>Fila<select id="fila">${opcoes(filas, filaId)}</select></label>
    <label>Guichê<select id="guiche">${opcoes(guiches, guicheId)}</select></label>
    ${
      atual
        ? `<p>${escapar(atual.guiche)} · ${escapar(atual.codigo ?? "Reserva em andamento")}</p>
      <button data-concluir="${atual.id}" ${atual.estado === "pendente" ? "disabled" : ""}>Concluir atendimento</button>`
        : `<button data-acao="chamar" ${guiche?.estado || !espera.length ? "disabled" : ""}>${guiche?.estado ? "Guichê ocupado" : "Chamar próxima senha"}</button>`
    }
    </div><h2>Aguardando</h2>${
      espera.length
        ? espera
            .map(
              (s) => `<div class="linha"><b>${escapar(s.codigo)}</b>
      <span>${escapar(s.nome)}</span><time>${hora(s.emitidaEm)}</time></div>`,
            )
            .join("")
        : vazio("A fila está vazia.")
    }</section>
    <section><h2>Atendimentos recentes</h2>${
      historico.length
        ? historico
            .map(
              (a) => `<article class="linha">
      <div><h3>${escapar(a.codigo ?? "Reservando senha")}</h3><p>${escapar(a.guiche)} · ${escapar(a.atendente)}</p></div>
      <span class="estado">${escapar(a.estado)}</span></article>`,
            )
            .join("")
        : vazio("Nenhum atendimento registrado.")
    }</section></div>`;
}

export function relatorios(filas, filtro, dados) {
  const { totais, equipe } = dados;
  const segundos = totais.esperaMediaSegundos;
  const tempo =
    segundos == null
      ? "—"
      : segundos < 60
        ? `${Math.round(segundos)} s`
        : `${(segundos / 60).toLocaleString("pt-BR", { maximumFractionDigits: 1 })} min`;
  const contagens = [
    ["Senhas emitidas", totais.emitidas],
    ["Chamadas", totais.chamadas],
    ["Concluídas", totais.concluidas],
    ["Espera média", tempo],
  ];
  return `<label class="filtro">Fila<select id="filtro"><option value="">Todas as filas</option>${opcoes(filas, filtro)}</select></label>
    <div class="metricas">${contagens.map(([nome, valor]) => `<div class="cartao"><span>${nome}</span><strong>${valor}</strong></div>`).join("")}</div>
    <h2>Atendimentos concluídos por pessoa</h2>${
      equipe.length
        ? equipe
            .map(
              (p) => `<div class="linha"><span>${escapar(p.atendente)}</span>
    <b>${p.concluidas}</b></div>`,
            )
            .join("")
        : vazio("Ainda não há atendimentos concluídos.")
    }`;
}

export function gestao(filas) {
  return `<div class="gestao"><section class="cartao"><h2>Criar fila</h2><form id="nova-fila">
    <label>Nome da fila<input name="nome" minlength="2" maxlength="80" required></label>
    <label>Prefixo da senha<input name="prefixo" pattern="[A-Za-z]{1,5}" maxlength="5" placeholder="Ex. TRI" required></label>
    <button>Criar fila</button></form></section>
    <section class="cartao"><h2>Renomear fila</h2><form id="renomear">
    <label>Fila<select name="id">${opcoes(filas)}</select></label>
    <label>Novo nome<input name="nome" minlength="2" maxlength="80" required></label><button>Salvar nome</button></form></section>
    <section class="cartao"><h2>Criar guichê</h2><form id="novo-guiche">
    <label>Nome do guichê<input name="nome" minlength="2" maxlength="80" required></label><button>Criar guichê</button></form></section>
    <section class="cartao"><h2>Cadastrar atendente</h2><form id="atendente">
    <label>Nome<input name="nome" minlength="2" maxlength="80" required></label>
    <label>E-mail<input name="email" type="email" required></label>
    <label>Senha inicial<input name="senha" type="password" minlength="8" maxlength="128" autocomplete="new-password" required></label>
    <button>Cadastrar atendente</button></form></section></div>`;
}

export function perfil(usuario) {
  return `<section class="cartao filtro"><h2>Dados da conta</h2><form id="perfil"><label>Nome
    <input name="nome" value="${escapar(usuario.nome)}" required minlength="2" maxlength="80"></label>
    <p>${escapar(usuario.email)} · ${escapar(usuario.papel)}</p><button>Salvar alterações</button></form></section>`;
}
