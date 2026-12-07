export function escapeHtml(value) {
  return String(value ?? "").replace(
    /[&<>"']/g,
    (character) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[character],
  );
}

const timeFormatter = new Intl.DateTimeFormat("pt-BR", { hour: "2-digit", minute: "2-digit" });
const dateTimeFormatter = new Intl.DateTimeFormat("pt-BR", { dateStyle: "short", timeStyle: "short" });
const numberFormatter = new Intl.NumberFormat("pt-BR");
const visitStatusLabels = new Map([
  ["pending", "Em reserva"],
  ["open", "Em atendimento"],
  ["completed", "Concluído"],
]);
const roleLabels = new Map([
  ["customer", "Cliente"],
  ["agent", "Atendente"],
  ["manager", "Gestor"],
]);
const formatTime = (timestamp) => timeFormatter.format(new Date(timestamp));
const formatDateTime = (timestamp) => dateTimeFormatter.format(new Date(timestamp));
const emptyState = (text) => `<p class="empty-state">${text}</p>`;

export function authentication(registration) {
  return `<div class="authentication">
    <section class="hero">
      <h1>Seu lugar<br><em>na fila.</em></h1>
      <p>Retire uma senha e acompanhe sua posição até ser chamado.</p>
      <div class="ticket-sample" aria-hidden="true"><div class="ticket-stub">FILA DIGITAL</div><div class="ticket-body">
        <span>Senha de atendimento</span><strong>A–001</strong><i class="barcode"></i></div></div>
    </section>
    <section class="auth-form"><h2>${registration ? "Criar conta" : "Entrar"}</h2>
      <form id="authentication">
        ${registration ? '<label>Nome<input name="name" autocomplete="name" minlength="2" maxlength="80" required></label>' : ""}
        <label>E-mail<input name="email" type="email" autocomplete="username" maxlength="254" required></label>
        <label>Senha<input name="password" type="password" autocomplete="${registration ? "new-password" : "current-password"}"
          ${registration ? 'minlength="8" placeholder="De 8 a 128 caracteres"' : ""} maxlength="128" required></label>
        <button>${registration ? "Criar conta e entrar" : "Entrar"} <span aria-hidden="true">→</span></button>
      </form><p class="toggle">${registration ? "Já tem uma conta?" : "Primeiro acesso?"}
        <button class="link" data-action="toggle">${registration ? "Entrar" : "Criar conta"}</button></p>
    </section></div>`;
}

export function dashboard(user, tab) {
  const tabs = [
    ["home", "Minhas senhas"],
    ["profile", "Perfil"],
  ];
  if (user.role !== "customer")
    tabs.splice(1, 0, ["counter", "Guichê"], ["reports", "Relatórios"]);
  if (user.role === "manager") tabs.splice(-1, 0, ["management", "Gestão"]);
  return `<div class="page-header"><div><p class="label">Atendimento</p><h1>${escapeHtml(tabs.find(([id]) => id === tab)?.[1])}</h1></div>
    <span class="identity">${escapeHtml(user.name)}</span></div>
    <nav aria-label="Menu principal">${tabs
      .map(
        ([id, name]) => `<a href="#${id}" ${tab === id ? 'aria-current="page"' : ""}>${name}</a>`,
      )
      .join("")}</nav>
    <div id="area" aria-busy="true"><p>Carregando…</p></div>`;
}

export function myTickets(queues, tickets, visits) {
  const statuses = new Map(visits.map((visit) => [visit.ticketId, visit.status]));
  const waitingQueueIds = new Set(tickets.filter((ticket) => ticket.position != null).map((ticket) => ticket.queueId));
  function ticketStatus(ticket) {
    if (ticket.position != null) return `Posição ${ticket.position}`;
    return statuses.get(ticket.id) === "completed" ? "Concluída" : "Chamada";
  }
  return `<div class="columns"><section><h2>Filas disponíveis</h2>
    ${queues
      .map(
        (queue) => `<article class="row"><div><h3>${escapeHtml(queue.name)}</h3>
      <p>${queue.waiting} em espera</p></div><button data-issue="${queue.id}"
      ${waitingQueueIds.has(queue.id) ? "disabled" : ""}>Retirar senha</button></article>`,
      )
      .join("")}
    </section><section><h2>Suas senhas</h2>
    ${
      tickets.length
        ? tickets
            .map(
              (ticket) => `<article class="ticket"><div class="ticket-header"><span>${escapeHtml(ticket.queue)}</span>
      <span class="status">${ticketStatus(ticket)}</span></div><strong>${escapeHtml(ticket.code)}</strong>
      <p>${ticket.calledAt ? `${escapeHtml(ticket.counter)} · Chamada às ${formatTime(ticket.calledAt)}` : "Aguardando chamada"}
        · ${formatDateTime(ticket.issuedAt)}</p></article>`,
            )
            .join("")
        : emptyState("Você ainda não retirou uma senha.")
    }</section></div>`;
}

export function options(items, selected) {
  return items
    .map(
      (item) =>
        `<option value="${item.id}" ${item.id === selected ? "selected" : ""}>${escapeHtml(item.name)}</option>`,
    )
    .join("");
}

export function serviceDesk(queues, counters, queueId, counterId, waitingList, history, userId) {
  const current = history.find(
    (visit) => visit.agentId === userId && ["open", "pending"].includes(visit.status),
  );
  const counter = counters.find((item) => item.id === counterId);
  return `<div class="columns"><section><h2>Chamar senhas</h2><div class="card">
    <label>Fila<select id="queue">${options(queues, queueId)}</select></label>
    <label>Guichê<select id="counter">${options(counters, counterId)}</select></label>
    ${
      current
        ? `<p>${escapeHtml(current.counter)} · ${escapeHtml(current.code ?? "Reserva em andamento")}</p>
      <button data-complete="${current.id}" ${current.status === "pending" ? "disabled" : ""}>Concluir atendimento</button>`
        : `<button data-action="callNext" ${!counter || counter.status || !waitingList.length ? "disabled" : ""}>${counter?.status ? "Guichê ocupado" : "Chamar próxima senha"}</button>`
    }
    </div><h2>Em espera</h2>${
      waitingList.length
        ? waitingList
            .map(
              (ticket) => `<div class="row"><b>${escapeHtml(ticket.code)}</b>
      <span>${escapeHtml(ticket.name)}</span><time>${formatTime(ticket.issuedAt)}</time></div>`,
            )
            .join("")
        : emptyState("A fila está vazia.")
    }</section>
    <section><h2>Atendimentos recentes</h2>${
      history.length
        ? history
            .map(
              (visit) => `<article class="row">
      <div><h3>${escapeHtml(visit.code ?? "Reservando senha")}</h3><p>${escapeHtml(visit.counter)} · ${escapeHtml(visit.agent)}</p></div>
      <span class="status">${visitStatusLabels.get(visit.status) ?? "Situação indisponível"}</span></article>`,
            )
            .join("")
        : emptyState("Ainda não há atendimentos.")
    }</section></div>`;
}

export function reports(queues, filter, report) {
  const { totals, staff } = report;
  const seconds = totals.averageWaitSeconds == null ? null : Math.round(totals.averageWaitSeconds);
  const duration =
    seconds == null
      ? "—"
      : seconds < 60
        ? `${seconds} s`
        : `${numberFormatter.format(Math.floor(seconds / 60))} min ${seconds % 60} s`;
  const metrics = [
    ["Senhas emitidas", numberFormatter.format(totals.issued)],
    ["Chamadas", numberFormatter.format(totals.called)],
    ["Atendimentos concluídos", numberFormatter.format(totals.completed)],
    ["Tempo médio até a chamada", duration, seconds == null ? "Sem chamadas registradas." : "Da emissão da senha à chamada."],
  ];
  return `<div class="filter"><label for="filter">Fila</label><select id="filter" aria-describedby="report-period"><option value="">Todas as filas</option>${options(queues, filter)}</select>
      <small id="report-period">Histórico completo da seleção.</small></div>
    <div class="metrics">${metrics.map(([name, value, detail]) => `<div class="card"><span>${name}</span><strong>${value}</strong>${detail ? `<small>${detail}</small>` : ""}</div>`).join("")}</div>
    <h2>Atendimentos concluídos por atendente</h2>${
      staff.length
        ? staff
            .map(
              (p) => `<div class="row"><span>${escapeHtml(p.agent)}</span>
    <b>${numberFormatter.format(p.completed)}</b></div>`,
            )
            .join("")
        : emptyState("Ainda não há atendimentos concluídos.")
    }`;
}

export function management(queues, counters) {
  const unusedQueues = queues.filter((queue) => queue.canDelete);
  return `<div class="management"><section class="card"><h2>Criar fila</h2><form id="new-queue">
    <label>Nome da fila<input name="name" minlength="2" maxlength="80" required></label>
    <label>Prefixo da senha<input name="prefix" pattern="[A-Za-z0-9]{1,5}" aria-describedby="prefix-help" placeholder="Ex.: FILA2" required>
      <small id="prefix-help">De 1 a 5 letras sem acento ou números.</small></label>
    <button>Criar fila</button></form></section>
    <section class="card"><h2>Renomear fila</h2><form id="rename">
    <label>Fila<select name="queueId">${options(queues)}</select></label>
    <label>Novo nome<input name="name" minlength="2" maxlength="80" required></label><button>Salvar nome</button></form></section>
    <section class="card"><h2>Excluir fila</h2>
    ${unusedQueues.length ? `<form id="delete-queue">
    <label>Fila sem senhas emitidas<select name="queueId" required>${options(unusedQueues)}</select></label>
    <button>Excluir fila</button></form>` : "<p>Nenhuma fila sem senhas emitidas disponível para exclusão.</p>"}</section>
    <section class="card"><h2>Criar guichê</h2><form id="new-counter">
    <label>Nome do guichê<input name="name" minlength="2" maxlength="80" required></label><button>Criar guichê</button></form></section>
    <section class="card"><h2>Renomear guichê</h2>
    ${counters.length ? `<form id="rename-counter">
    <label>Guichê<select name="counterId" required>${options(counters)}</select></label>
    <label>Novo nome<input name="name" minlength="2" maxlength="80" required></label>
    <button>Salvar nome</button></form>` : "<p>Nenhum guichê cadastrado.</p>"}</section>
    <section class="card"><h2>Excluir guichê</h2>
    ${counters.length ? `<form id="delete-counter">
    <label>Guichê<select name="counterId" required>${options(counters)}</select></label>
    <button>Excluir guichê</button></form>` : "<p>Nenhum guichê cadastrado.</p>"}</section>
    <section class="card"><h2>Cadastrar atendente</h2><form id="agent">
    <label>Nome<input name="name" minlength="2" maxlength="80" required></label>
    <label>E-mail<input name="email" type="email" required></label>
    <label>Senha inicial<input name="password" type="password" minlength="8" maxlength="128" autocomplete="new-password" required></label>
    <button>Cadastrar atendente</button></form></section></div>`;
}

export function profile(user) {
  return `<section class="card filter"><h2>Dados da conta</h2><form id="profile"><label>Nome
    <input name="name" value="${escapeHtml(user.name)}" required minlength="2" maxlength="80"></label>
    <p>${escapeHtml(user.email)} · ${roleLabels.get(user.role) ?? "Perfil desconhecido"}</p><button>Salvar alterações</button></form></section>`;
}
