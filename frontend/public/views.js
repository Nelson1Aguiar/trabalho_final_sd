export function escapeHtml(value) {
  return String(value ?? "").replace(
    /[&<>"']/g,
    (c) =>
      ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[
        c
      ],
  );
}
const e = escapeHtml;
const roles = { manager: "Gestor", agent: "Atendente", customer: "Cliente" };
const pages = {
  home: ["Minhas senhas", "ticket", "Retire uma senha e acompanhe sua vez."],
  counter: [
    "Guichê",
    "storefront",
    "Chame a próxima senha e acompanhe os atendimentos.",
  ],
  reports: [
    "Relatórios",
    "chart-bar",
    "Consulte os resultados de atendimento por fila.",
  ],
  management: [
    "Gestão",
    "sliders-horizontal",
    "Organize as filas, os guichês e o acesso da equipe.",
  ],
  profile: [
    "Perfil",
    "user-circle",
    "Consulte os dados e as permissões da sua conta.",
  ],
};
const time = new Intl.DateTimeFormat("pt-BR", {
  hour: "2-digit",
  minute: "2-digit",
});
const dateTime = new Intl.DateTimeFormat("pt-BR", {
  dateStyle: "short",
  timeStyle: "short",
});
const number = new Intl.NumberFormat("pt-BR");
const icon = (name) => `<i class="ph ph-${name}" aria-hidden="true"></i>`;
const tile = (name, tone = "") =>
  `<span class="tile ${tone}">${icon(name)}</span>`;
const pill = (text, tone = "") =>
  `<span class="pill ${tone}">${e(text)}</span>`;
const empty = (symbol, title, explanation = "") =>
  `<div class="empty">${tile(symbol)}<div><strong>${title}</strong>${explanation ? `<p>${explanation}</p>` : ""}</div></div>`;
const sectionHead = (symbol, title, extra = "") =>
  `<div class="section-head"><h2>${icon(symbol)}${title}</h2>${extra}</div>`;
const count = (value) => `<span class="count">${number.format(value)}</span>`;
const states = {
  pending: "Em reserva",
  open: "Em atendimento",
  completed: "Concluído",
};
function initials(name) {
  const words = name.trim().split(/\s+/u);
  return e(
    (words[0][0] + (words.length > 1 ? words.at(-1)[0] : "")).toLocaleUpperCase(
      "pt-BR",
    ),
  );
}
export function identity(user) {
  return `<span class="avatar">${initials(user.name)}</span><span class="id-text">${e(user.name)}<small>${roles[user.role]}</small></span>`;
}
function passwordField(label, name, creating = true) {
  return `<label>${label}<span class="password"><input name="${name}" type="password" autocomplete="${creating ? "new-password" : "current-password"}" ${creating ? 'minlength="8"' : ""} maxlength="128" required><button type="button" class="icon-btn" data-action="password" aria-label="Mostrar senha" aria-pressed="false">${icon("eye")}</button></span>${creating ? "<small>Use de 8 a 128 caracteres.</small>" : ""}</label>`;
}
export function authentication(registration) {
  return `<div class="auth-layout" id="workspace" tabindex="-1">
    <section class="auth-form"><div class="auth-wrap">${tile(registration ? "user-plus" : "sign-in")}
      <h1>${registration ? "Crie sua conta" : "Boas-vindas"}</h1>
      <p>${registration ? "Cadastre seus dados para retirar uma senha." : "Entre para acessar suas filas de atendimento."}</p>
      <form id="authentication">${registration ? '<label>Nome<input name="name" autocomplete="name" minlength="2" maxlength="80" required></label>' : ""}
        <label>E-mail<input name="email" type="email" autocomplete="username" placeholder="voce@exemplo.com" maxlength="254" required></label>
        ${passwordField("Senha", "password", registration)}
        <button type="submit">${registration ? "Criar conta e entrar" : "Entrar"}${icon("arrow-right")}</button>
      </form><p class="toggle">${registration ? "Já tem uma conta?" : "Primeiro acesso?"} <button class="text-btn" data-action="toggle">${registration ? "Entrar" : "Criar conta"}</button></p>
    </div></section>
    <aside class="poster"><div class="poster-content"><h2>Acompanhe<br><em>sua senha.</em></h2>
    <p>Acompanhe sua posição e receba um aviso quando sua senha for chamada.</p></div>
    <div class="paper-stack" aria-hidden="true"><div class="paper-back"></div><div class="paper"><div class="paper-title">${icon("ticket")} Fila Digital</div><small>Senha de atendimento</small><b>A–001</b><div class="paper-stub"><i class="barcode"></i>${icon("arrow-up-right")}</div></div></div></aside>
  </div>`;
}
function allowedPages(role) {
  if (role === "manager")
    return ["home", "counter", "reports", "management", "profile"];
  if (role === "agent") return ["home", "counter", "reports", "profile"];
  return ["home", "profile"];
}
export function dashboard(user, tab) {
  const links = allowedPages(user.role).map((key) => {
    const [label, symbol] = pages[key];
    return `<a href="#${key}" ${tab === key ? 'aria-current="page"' : ""}>${icon(symbol)}<span>${label}</span></a>`;
  });
  return `<div class="shell"><nav class="sidebar" aria-label="Menu principal">${links.join("")}</nav>
    <section class="work" id="workspace" tabindex="-1"><div class="page-head"><h1>${pages[tab][0]}</h1><p>${pages[tab][2]}</p></div>
    <div id="area" aria-busy="true"><p class="loading">Carregando…</p></div></section></div>`;
}
const asTime = (value) => time.format(new Date(value));
const asDate = (value) => dateTime.format(new Date(value));
export function myTickets(queues, tickets, visits) {
  const status = new Map(visits.map((v) => [v.ticketId, v.status]));
  const completed = (t) => status.get(t.id) === "completed";
  const waiting = new Set(
    tickets.filter((t) => t.position != null).map((t) => t.queueId),
  );
  const active = tickets.filter((ticket) => !completed(ticket));
  const past = tickets.filter(completed);
  const ticketCard = (t) => {
    const done = completed(t);
    const called = t.calledAt && !done;
    return `<article class="pass ${done ? "finished" : called ? "called" : ""}">
      <div class="pass-head"><span>${icon("ticket")}${e(t.queue)}</span>${pill(done ? "Concluída" : called ? "Chamada" : "Em espera", called ? "mint" : "")}</div>
      <strong class="pass-code">${e(t.code)}</strong><p>${t.calledAt ? `${e(t.counter)} · ${asTime(t.calledAt)}` : `Posição na fila <b>${t.position}ª</b>`}</p>
      <div class="pass-foot">${icon("clock")}Emitida em ${asDate(t.issuedAt)}</div></article>`;
  };
  return `<div class="split ${active.length ? "active-tickets" : ""}"><section class="panel">${sectionHead("stack", "Filas disponíveis", count(queues.length))}
    <div class="rows">${
      queues
        .map(
          (
            q,
          ) => `<article class="item">${tile("stack")}<div class="grow"><h3>${e(q.name)}</h3><p>${number.format(q.waiting)} em espera</p></div>
    <button class="compact" data-issue="${e(q.id)}" ${waiting.has(q.id) ? "disabled" : ""}>${waiting.has(q.id) ? "Senha retirada" : "Retirar senha"}</button></article>`,
        )
        .join("") ||
      empty(
        "stack",
        "Nenhuma fila disponível",
        "As filas cadastradas aparecerão aqui.",
      )
    }</div></section>
    <section class="panel">${sectionHead("ticket", "Suas senhas", count(tickets.length))}<div class="passes">${active.map(ticketCard).join("") || empty("ticket", past.length ? "Nenhuma senha em andamento." : "Você ainda não retirou uma senha.", "Escolha uma fila disponível para começar.")}
      ${past.length ? `<details class="past-tickets"><summary>Senhas concluídas (${past.length})</summary>${past.map(ticketCard).join("")}</details>` : ""}</div></section></div>`;
}
function options(items, selected) {
  return items
    .map(
      (item) =>
        `<option value="${e(item.id)}"${item.id === selected ? " selected" : ""}>${e(item.name)}</option>`,
    )
    .join("");
}
export function serviceDesk(
  queues,
  counters,
  queueId,
  counterId,
  waitingList,
  history,
  userId,
) {
  const current = history.find(
    (v) => v.agentId === userId && ["open", "pending"].includes(v.status),
  );
  const counter = counters.find((c) => c.id === counterId);
  return `<section class="panel desk">${sectionHead("megaphone", "Chamar senhas")}
    <div class="desk-controls"><label>Fila<select id="queue">${options(queues, queueId) || "<option>Nenhuma fila</option>"}</select></label>
    <label>Guichê<select id="counter">${options(counters, counterId) || "<option>Nenhum guichê</option>"}</select></label>
    ${
      current
        ? `<button data-complete="${e(current.id)}" ${current.status === "pending" ? "disabled" : ""}>${icon("check-circle")}Concluir atendimento</button>`
        : `<button data-action="callNext" ${!counter || counter.status || !waitingList.length ? "disabled" : ""}>${icon("megaphone")}${counter?.status ? "Guichê ocupado" : "Chamar próxima senha"}</button>`
    }</div>
    ${current ? `<div class="now-serving">${icon("ticket")} ${e(current.code ?? "Reserva em andamento")} · ${e(current.counter)}</div>` : ""}</section>
    <div class="split"><section class="panel">${sectionHead("users-three", "Em espera", count(waitingList.length))}
    ${waitingList.map((t, i) => `<div class="item"><span class="place">${i + 1}º</span><div class="grow"><h3>${e(t.code)}</h3><p>${e(t.name)}</p></div><time>${asTime(t.issuedAt)}</time></div>`).join("") || empty("users-three", "A fila está vazia.", "As próximas senhas aparecerão aqui.")}</section>
    <section class="panel">${sectionHead("clock-counter-clockwise", "Atendimentos recentes")}
    ${history.map((v) => `<article class="item"><div class="grow"><h3>${e(v.code ?? "Reservando senha")}</h3><p>${e(v.counter)} · ${e(v.agent)}</p></div>${pill(states[v.status] ?? "Indisponível", v.status === "open" ? "mint" : "")}</article>`).join("") || empty("clock", "Ainda não há atendimentos.")}</section></div>`;
}
export function reports(queues, filter, report) {
  const { totals, staff } = report;
  const seconds =
    totals.averageWaitSeconds == null
      ? null
      : Math.round(totals.averageWaitSeconds);
  const duration =
    seconds == null
      ? "—"
      : seconds < 60
        ? `${seconds} s`
        : `${number.format(Math.floor(seconds / 60))} min ${seconds % 60} s`;
  const metrics = [
    ["ticket", "Senhas emitidas", number.format(totals.issued)],
    ["megaphone", "Chamadas", number.format(totals.called)],
    [
      "check-circle",
      "Atendimentos concluídos",
      number.format(totals.completed),
    ],
    ["timer", "Tempo médio até a chamada", duration],
  ];
  const max = Math.max(1, ...staff.map((person) => person.completed));
  return `<div class="report-filter"><label for="filter">Fila<select id="filter"><option value="">Todas as filas</option>${options(queues, filter)}</select></label><span>${icon("calendar-blank")}Histórico completo</span></div>
    <div class="metrics">${metrics.map(([symbol, title, value]) => `<article class="metric">${tile(symbol)}<h2>${title}</h2><strong>${value}</strong></article>`).join("")}</div>
    <section class="panel">${sectionHead("chart-bar", "Atendimentos concluídos por atendente")}
    ${staff.map((p) => `<div class="performance"><span class="avatar">${initials(p.agent)}</span><div class="grow"><h3>${e(p.agent)}</h3><meter min="0" max="${max}" value="${p.completed}" aria-label="Atendimentos concluídos">${p.completed}</meter></div><strong>${number.format(p.completed)}</strong></div>`).join("") || empty("chart-bar", "Ainda não há atendimentos concluídos.", "A distribuição por atendente aparecerá após a primeira conclusão.")}</section>`;
}
const adminGroups = {
  queues: ["Filas", "stack"],
  counters: ["Guichês", "storefront"],
  agents: ["Atendentes", "identification-badge"],
};
export function management(queues, counters, group) {
  const nav = Object.entries(adminGroups)
    .map(
      ([key, [name, symbol]]) =>
        `<button class="segment" type="button" data-group="${key}" aria-pressed="${group === key}">${icon(symbol)}${name}</button>`,
    )
    .join("");
  const isQueue = group === "queues";
  const items = isQueue ? queues : counters;
  const entity = isQueue ? "fila" : "guichê";
  const rows = items
    .map((item) => {
      const canDelete = !isQueue || item.canDelete;
      const restriction = "A fila já emitiu senhas.";
      return `<article class="item resource" data-search="${e([item.name, item.prefix, item.agent].filter(Boolean).join(" "))}">${tile(isQueue ? "stack" : "storefront")}<div class="grow"><h3>${e(item.name)}</h3>
      <p>${isQueue ? `Prefixo ${e(item.prefix)} · ${item.waiting} em espera` : e(item.agent ?? "Sem atendente em atendimento")}</p></div>
      ${!isQueue ? pill(item.status ? "Ocupado" : "Livre", item.status ? "" : "mint") : ""}
      <div class="row-actions"><button class="icon-btn" data-editor="${isQueue ? "rename" : "rename-counter"}" data-id="${e(item.id)}" aria-label="Renomear ${e(item.name)}" title="Renomear ${entity}">${icon("pencil-simple")}</button>
      <button class="icon-btn danger-text" data-editor="${isQueue ? "delete-queue" : "delete-counter"}" data-id="${e(item.id)}" aria-label="Excluir ${e(item.name)}" title="${canDelete ? "Excluir " + entity : restriction}" ${canDelete ? "" : "disabled"}>${icon("trash")}</button></div></article>`;
    })
    .join("");
  const listing = `<section class="panel">${sectionHead(adminGroups[group][1], `${adminGroups[group][0]} ${isQueue ? "cadastradas" : "cadastrados"}`, `<button data-editor="${isQueue ? "new-queue" : "new-counter"}">${icon("plus")}${isQueue ? "Criar fila" : "Criar guichê"}</button>`)}
    ${items.length ? `<label class="search-box">${icon("magnifying-glass")}<input id="resource-search" type="search" aria-label="Buscar ${adminGroups[group][0].toLowerCase()}" placeholder="Buscar ${adminGroups[group][0].toLowerCase()}"></label><p id="no-matches" class="empty" role="status" hidden>Nenhum resultado para esta busca.</p>` : ""}
    ${rows || empty(adminGroups[group][1], `Nenhum${isQueue ? "a fila cadastrada" : " guichê cadastrado"}.`)}</section>`;
  return `<div class="segments" role="group" aria-label="Áreas da gestão">${nav}</div>${
    group === "agents"
      ? `<section class="panel form-panel">${sectionHead("user-plus", "Cadastrar atendente")}<p class="subtext">Crie uma conta com acesso ao guichê e aos relatórios.</p>
    <form id="agent"><label>Nome<input name="name" autocomplete="off" minlength="2" maxlength="80" required></label><label>E-mail<input name="email" type="email" maxlength="254" required></label>${passwordField("Senha inicial", "password")}<div class="form-footer"><button type="submit">${icon("user-plus")}Cadastrar atendente</button></div></form></section>`
      : listing
  }`;
}
export function editorForm(action, item) {
  const removing = action.startsWith("delete");
  const creating = action.startsWith("new");
  const isQueue = ["new-queue", "rename", "delete-queue"].includes(action);
  const entity = isQueue ? "fila" : "guichê";
  const title = `${removing ? "Excluir" : creating ? "Criar" : "Renomear"} ${entity}`;
  return `<div class="dialog-head">${tile(removing ? "trash" : creating ? "plus" : "pencil-simple")}<button type="button" class="icon-btn" data-close aria-label="Fechar">${icon("x")}</button></div>
    <h2 id="dialog-title">${title}</h2><form id="${action}">
    ${item ? `<input type="hidden" name="${isQueue ? "queueId" : "counterId"}" value="${e(item.id)}">` : ""}
    ${removing ? `<p>Deseja excluir <strong>${e(item.name)}</strong>? ${isQueue ? "Esta fila deixará de aceitar senhas." : "Este guichê deixará de estar disponível para chamadas."}</p>` : `<label>${creating ? (isQueue ? "Nome da fila" : "Nome do guichê") : "Novo nome"}<input name="name" autocomplete="off" value="${e(item?.name ?? "")}" minlength="2" maxlength="80" required></label>`}
    ${action === "new-queue" ? '<label>Prefixo da senha<input name="prefix" pattern="[A-Za-z0-9]{1,5}" maxlength="5" placeholder="Ex.: GER" required><small>De 1 a 5 letras sem acento ou números.</small></label>' : ""}
    <p class="inline-error" role="alert" hidden></p><div class="form-footer"><button type="button" class="secondary" data-close ${removing ? "autofocus" : ""}>Cancelar</button><button class="${removing ? "destructive" : ""}" type="submit">${creating || removing ? title : "Salvar nome"}</button></div></form>`;
}
export function profile(user) {
  const permissions = {
    customer: "Você pode retirar senhas e acompanhar suas chamadas.",
    agent:
      "Você pode chamar senhas, concluir atendimentos e consultar relatórios.",
    manager:
      "Você pode gerenciar filas, guichês e atendentes, realizar chamadas e consultar relatórios.",
  };
  return `<div class="profile-layout"><section class="profile-card"><div class="profile-cover"></div><div class="profile-body"><span class="avatar large">${initials(user.name)}</span><h2>${e(user.name)}</h2><p>${e(user.email)}</p>${pill(roles[user.role])}<div class="access"><h3>${icon("shield-check")}Seu acesso</h3><p>${permissions[user.role]}</p></div></div></section>
    <section class="panel form-panel">${sectionHead("identification-card", "Dados da conta")}<form id="profile"><label>Nome de exibição<input name="name" autocomplete="name" value="${e(user.name)}" minlength="2" maxlength="80" required><small>Usado para identificar você nos atendimentos.</small></label>
    <label>E-mail de acesso<input type="email" value="${e(user.email)}" readonly><small>O e-mail é o identificador de login da conta.</small></label>
    <div class="form-footer"><button type="submit" disabled>${icon("check")}Salvar alterações</button></div></form></section></div>`;
}
