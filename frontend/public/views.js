export function escapeHtml(value) {
  return String(value ?? "").replace(
    /[&<>"']/g,
    (character) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[character],
  );
}

const timeFormatter = new Intl.DateTimeFormat("en-US", { hour: "2-digit", minute: "2-digit" });
const dateTimeFormatter = new Intl.DateTimeFormat("en-US", { dateStyle: "short", timeStyle: "short" });
const formatTime = (timestamp) => timeFormatter.format(new Date(timestamp));
const formatDateTime = (timestamp) => dateTimeFormatter.format(new Date(timestamp));
const emptyState = (text) => `<p class="empty-state">${text}</p>`;

export function authentication(registration) {
  return `<div class="authentication">
    <section class="hero">
      <h1>Your place<br><em>in line.</em></h1>
      <p>Take a ticket and track your place until an agent calls you.</p>
      <div class="ticket-sample" aria-hidden="true"><div class="ticket-stub">QUEUE DESK</div><div class="ticket-body">
        <span>Queue ticket</span><strong>A–001</strong><i class="barcode"></i></div></div>
    </section>
    <section class="auth-form"><h2>${registration ? "Create account" : "Sign in"}</h2>
      <form id="authentication">
        ${registration ? '<label>Name<input name="name" autocomplete="name" minlength="2" maxlength="80" required></label>' : ""}
        <label>Email<input name="email" type="email" autocomplete="username" maxlength="254" required></label>
        <label>Password<input name="password" type="password" autocomplete="${registration ? "new-password" : "current-password"}"
          ${registration ? 'minlength="8" placeholder="At least 8 characters"' : ""} maxlength="128" required></label>
        <button>${registration ? "Create account and sign in" : "Sign in"} <span aria-hidden="true">→</span></button>
      </form><p class="toggle">${registration ? "Already have an account?" : "New here?"}
        <button class="link" data-action="toggle">${registration ? "Sign in" : "Create account"}</button></p>
    </section></div>`;
}

export function dashboard(user, tab) {
  const tabs = [
    ["home", "My tickets"],
    ["profile", "Profile"],
  ];
  if (user.role !== "customer")
    tabs.splice(1, 0, ["counter", "Counter"], ["reports", "Reports"]);
  if (user.role === "manager") tabs.splice(-1, 0, ["management", "Management"]);
  return `<div class="page-header"><div><p class="label">Customer service</p><h1>${escapeHtml(tabs.find(([id]) => id === tab)?.[1])}</h1></div>
    <span class="identity">${escapeHtml(user.name)}</span></div>
    <nav aria-label="Workspace">${tabs
      .map(
        ([id, name]) => `<a href="#${id}" ${tab === id ? 'aria-current="page"' : ""}>${name}</a>`,
      )
      .join("")}</nav>
    <div id="area" aria-busy="true"><p>Loading…</p></div>`;
}

export function myTickets(queues, tickets, visits) {
  const statuses = new Map(visits.map((visit) => [visit.ticketId, visit.status]));
  const waitingQueueIds = new Set(tickets.filter((ticket) => ticket.position != null).map((ticket) => ticket.queueId));
  function ticketStatus(ticket) {
    if (ticket.position != null) return `Position ${ticket.position}`;
    return statuses.get(ticket.id) === "completed" ? "Completed" : "Called";
  }
  return `<div class="columns"><section><h2>Available queues</h2>
    ${queues
      .map(
        (queue) => `<article class="row"><div><h3>${escapeHtml(queue.name)}</h3>
      <p>${queue.waiting} waiting</p></div><button data-issue="${queue.id}"
      ${waitingQueueIds.has(queue.id) ? "disabled" : ""}>Take a ticket</button></article>`,
      )
      .join("")}
    </section><section><h2>Your tickets</h2>
    ${
      tickets.length
        ? tickets
            .map(
              (ticket) => `<article class="ticket"><div class="ticket-header"><span>${escapeHtml(ticket.queue)}</span>
      <span class="status">${ticketStatus(ticket)}</span></div><strong>${escapeHtml(ticket.code)}</strong>
      <p>${ticket.calledAt ? `${escapeHtml(ticket.counter)} · Called at ${formatTime(ticket.calledAt)}` : "Waiting to be called"}
        · ${formatDateTime(ticket.issuedAt)}</p></article>`,
            )
            .join("")
        : emptyState("You haven’t taken a ticket yet.")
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
  return `<div class="columns"><section><h2>Call tickets</h2><div class="card">
    <label>Queue<select id="queue">${options(queues, queueId)}</select></label>
    <label>Counter<select id="counter">${options(counters, counterId)}</select></label>
    ${
      current
        ? `<p>${escapeHtml(current.counter)} · ${escapeHtml(current.code ?? "Reservation in progress")}</p>
      <button data-complete="${current.id}" ${current.status === "pending" ? "disabled" : ""}>Complete visit</button>`
        : `<button data-action="callNext" ${counter?.status || !waitingList.length ? "disabled" : ""}>${counter?.status ? "Counter busy" : "Call next ticket"}</button>`
    }
    </div><h2>Waiting</h2>${
      waitingList.length
        ? waitingList
            .map(
              (ticket) => `<div class="row"><b>${escapeHtml(ticket.code)}</b>
      <span>${escapeHtml(ticket.name)}</span><time>${formatTime(ticket.issuedAt)}</time></div>`,
            )
            .join("")
        : emptyState("The queue is empty.")
    }</section>
    <section><h2>Recent visits</h2>${
      history.length
        ? history
            .map(
              (visit) => `<article class="row">
      <div><h3>${escapeHtml(visit.code ?? "Reserving ticket")}</h3><p>${escapeHtml(visit.counter)} · ${escapeHtml(visit.agent)}</p></div>
      <span class="status">${escapeHtml(visit.status)}</span></article>`,
            )
            .join("")
        : emptyState("No visits yet.")
    }</section></div>`;
}

export function reports(queues, filter, report) {
  const { totals, staff } = report;
  const seconds = totals.averageWaitSeconds;
  const duration =
    seconds == null
      ? "—"
      : seconds < 60
        ? `${Math.round(seconds)} s`
        : `${(seconds / 60).toLocaleString("en-US", { maximumFractionDigits: 1 })} min`;
  const metrics = [
    ["Tickets issued", totals.issued],
    ["Calls", totals.called],
    ["Completed visits", totals.completed],
    ["Average wait", duration],
  ];
  return `<label class="filter">Queue<select id="filter"><option value="">All queues</option>${options(queues, filter)}</select></label>
    <div class="metrics">${metrics.map(([name, value]) => `<div class="card"><span>${name}</span><strong>${value}</strong></div>`).join("")}</div>
    <h2>Completed visits by agent</h2>${
      staff.length
        ? staff
            .map(
              (p) => `<div class="row"><span>${escapeHtml(p.agent)}</span>
    <b>${p.completed}</b></div>`,
            )
            .join("")
        : emptyState("No completed visits yet.")
    }`;
}

export function management(queues) {
  return `<div class="management"><section class="card"><h2>Create queue</h2><form id="new-queue">
    <label>Queue name<input name="name" minlength="2" maxlength="80" required></label>
    <label>Ticket prefix<input name="prefix" pattern="[A-Za-z]{1,5}" maxlength="5" placeholder="e.g. TRI" required></label>
    <button>Create queue</button></form></section>
    <section class="card"><h2>Rename queue</h2><form id="rename">
    <label>Queue<select name="id">${options(queues)}</select></label>
    <label>New name<input name="name" minlength="2" maxlength="80" required></label><button>Save name</button></form></section>
    <section class="card"><h2>Create counter</h2><form id="new-counter">
    <label>Counter name<input name="name" minlength="2" maxlength="80" required></label><button>Create counter</button></form></section>
    <section class="card"><h2>Register agent</h2><form id="agent">
    <label>Name<input name="name" minlength="2" maxlength="80" required></label>
    <label>Email<input name="email" type="email" required></label>
    <label>Initial password<input name="password" type="password" minlength="8" maxlength="128" autocomplete="new-password" required></label>
    <button>Register agent</button></form></section></div>`;
}

export function profile(user) {
  return `<section class="card filter"><h2>Account details</h2><form id="profile"><label>Name
    <input name="name" value="${escapeHtml(user.name)}" required minlength="2" maxlength="80"></label>
    <p>${escapeHtml(user.email)} · ${escapeHtml(user.role)}</p><button>Save changes</button></form></section>`;
}
