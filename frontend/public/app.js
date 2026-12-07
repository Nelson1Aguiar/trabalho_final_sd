import {
  authentication,
  dashboard,
  myTickets,
  serviceDesk,
  reports,
  management,
  profile,
  identity,
  editorForm,
} from "./views.js";
import { apiUrl, loadEndpoints } from "./endpoints.js";

const content = document.querySelector("#content");
const signOut = document.querySelector("#signOut");
const notices = document.querySelector("#notices");
let token = sessionStorage.getItem("queue-desk.token");
let user;
let socket;
const endpoints = await loadEndpoints(location.origin).catch((error) => {
  content.textContent =
    "Não foi possível carregar a configuração dos serviços. Atualize a página para tentar novamente.";
  throw error;
});
const sessionBar = document.querySelector("#session");
const editor = document.querySelector("#editor");
let managementGroup = "queues";
let managementSearch = "";
let resources = { queues: [], counters: [] };
let registration = false;
let tab = "home";
let queueId,
  counterId,
  filter = "";
let revision = 0;
let lastMarkup = "";
let refreshTimer;
const receivedNotices = new Set();
const invalidPrefixMessage =
  "Use de 1 a 5 letras sem acento ou números no prefixo.";
const errorMessages = new Map([
  [
    "invalid_registration",
    "Informe o nome, um e-mail válido e uma senha de 8 a 128 caracteres.",
  ],
  ["email_taken", "Já existe uma conta com este e-mail."],
  ["invalid_name", "O nome deve ter de 2 a 80 caracteres."],
  ["counter_name_taken", "Já existe um guichê com este nome."],
  ["invalid_call", "Selecione uma fila e tente chamar a senha novamente."],
  ["counter_not_found", "Guichê não encontrado."],
  [
    "call_already_active",
    "O guichê ou atendente já tem um atendimento em andamento.",
  ],
  ["queue_empty", "A fila está vazia."],
  ["queue_not_found", "Fila não encontrada."],
  [
    "queue_has_tickets",
    "Esta fila já teve uma senha emitida e não pode ser excluída.",
  ],
  ["visit_not_open", "O atendimento ainda não foi iniciado."],
  ["invalid_prefix", invalidPrefixMessage],
  ["invalid_queue", "Confira o nome e o prefixo da fila."],
  ["prefix_taken", "Este prefixo já está em uso."],
  [400, "Confira os dados informados e tente novamente."],
  [403, "Você não tem permissão para realizar esta ação."],
  [404, "O registro solicitado não foi encontrado."],
  [
    409,
    "A operação não pôde ser concluída. Atualize a página e tente novamente.",
  ],
]);
const requestFailed =
  "Não foi possível concluir a solicitação. Tente novamente.";

class RequestError extends Error {}

function showNotice(text, error = false) {
  const notice = document.createElement("p");
  const message = document.createElement("span");
  message.textContent = text;
  const dismiss = document.createElement("button");
  dismiss.type = "button";
  dismiss.className = "dismiss";
  dismiss.setAttribute("aria-label", "Fechar aviso");
  dismiss.innerHTML = '<i class="ph ph-x" aria-hidden="true"></i>';
  dismiss.addEventListener("click", () => notice.remove());
  notice.append(message, dismiss);
  if (notices.childElementCount >= 2) notices.firstElementChild.remove();
  notice.className = error ? "error" : "success";
  notices.append(notice);
  setTimeout(() => notice.remove(), 7000);
}

function showError(error) {
  const message = error instanceof RequestError ? error.message : requestFailed;
  if (editor.open) {
    const feedback = editor.querySelector(".inline-error");
    feedback.textContent = message;
    feedback.hidden = false;
    return;
  }
  const area = document.querySelector('#area[aria-busy="true"]');
  if (area) {
    area.innerHTML =
      '<div class="empty"><div><strong>Não foi possível carregar esta página.</strong></div><button data-action="retry">Tentar novamente</button></div>';
    area.setAttribute("aria-busy", "false");
  }
  showNotice(message, true);
}

async function api(path, method = "GET", request) {
  const response = await fetch(apiUrl(endpoints, path), {
    method,
    headers: {
      "content-type": "application/json",
      ...(token ? { authorization: `Bearer ${token}` } : {}),
    },
    body: request === undefined ? undefined : JSON.stringify(request),
  }).catch(() => {
    throw new RequestError(
      "Não foi possível conectar ao servidor. Tente novamente.",
    );
  });
  if (response.status === 401) {
    if (token) endSession();
    throw new RequestError(
      path === "users/login"
        ? "E-mail ou senha incorretos."
        : "Sua sessão expirou. Entre novamente para continuar.",
    );
  }
  const value = await response.json().catch(() => null);
  if (!response.ok) {
    throw new RequestError(
      errorMessages.get(value?.code) ??
        errorMessages.get(response.status) ??
        requestFailed,
    );
  }
  return value;
}

function endSession() {
  socket?.disconnect();
  sessionStorage.removeItem("queue-desk.token");
  token = user = null;
  receivedNotices.clear();
  notices.replaceChildren();
  revision++;
  sessionBar.hidden = true;
  editor.close();
  managementGroup = "queues";
  managementSearch = "";
  resources = { queues: [], counters: [] };
  registration = false;
  renderPage();
  window.scrollTo(0, 0);
}

function scheduleRefresh() {
  if (!user || !["home", "counter", "reports"].includes(tab) || refreshTimer)
    return;
  refreshTimer = setTimeout(() => {
    refreshTimer = null;
    refresh().catch(showError);
  }, 120);
}

function startSession(session) {
  token = session.token;
  user = session.user;
  sessionStorage.setItem("queue-desk.token", token);
  connect();
  renderPage();
}

function connect() {
  socket?.disconnect();
  if (!window.io) return;
  socket = window.io(endpoints.notifications, {
    auth: { token },
    transports: ["websocket"],
  });
  for (const event of ["connect", "sync", "queue.updated"])
    socket.on(event, scheduleRefresh);
  socket.on("notice", (notice) => {
    if (receivedNotices.has(notice.id)) return;
    receivedNotices.add(notice.id);
    if (receivedNotices.size > 200)
      receivedNotices.delete(receivedNotices.values().next().value);
    showNotice(notice.text);
  });
}

function renderPage() {
  if (!user) {
    content.innerHTML = authentication(registration);
    document.title =
      (registration ? "Criar conta" : "Entrar") + " · Fila Digital";
    return;
  }
  const allowedTabs = ["home", "profile"];
  if (user.role !== "customer") allowedTabs.push("counter", "reports");
  if (user.role === "manager") allowedTabs.push("management");
  const destination = location.hash.slice(1);
  tab = allowedTabs.includes(destination) ? destination : "home";
  sessionBar.hidden = false;
  const accountLink = document.querySelector("#identity");
  accountLink.innerHTML = identity(user);
  accountLink.setAttribute("aria-label", "Perfil de " + user.name);

  if (editor.open) editor.close();
  lastMarkup = "";
  content.innerHTML = dashboard(user, tab);
  document.title = content.querySelector("h1").textContent + " · Fila Digital";
  refresh().catch(showError);
}

async function refresh() {
  if (!user) return;
  const requestRevision = ++revision;
  const area = document.querySelector("#area");
  let html;
  if (tab === "home") {
    const [queues, tickets, history] = await Promise.all([
      api("queues"),
      api("queues/my-tickets"),
      api("visits"),
    ]);
    html = myTickets(queues, tickets, history);
  } else if (tab === "counter") {
    const [queues, counters, history] = await Promise.all([
      api("queues"),
      api("visits/counters"),
      api("visits"),
    ]);
    if (requestRevision !== revision) return;
    if (!queues.some((queue) => queue.id === queueId)) queueId = queues[0]?.id;
    if (!counters.some((counter) => counter.id === counterId))
      counterId = counters[0]?.id;
    const waitingList = queueId ? await api(`queues/${queueId}/waiting`) : [];
    if (requestRevision !== revision) return;
    html = serviceDesk(
      queues,
      counters,
      queueId,
      counterId,
      waitingList,
      history,
      user.id,
    );
  } else if (tab === "reports") {
    const [queues, report] = await Promise.all([
      api("queues"),
      api("reports" + (filter ? "?queueId=" + filter : "")),
    ]);
    html = reports(queues, filter, report);
  } else if (tab === "management") {
    const [queues, counters] = await Promise.all([
      api("queues"),
      api("visits/counters"),
    ]);
    if (requestRevision !== revision) return;
    resources = { queues, counters };
    html = management(queues, counters, managementGroup);
  } else {
    html = profile(user);
  }
  if (requestRevision !== revision || !area.isConnected) return;
  if (lastMarkup !== html) {
    const focusedId = area.contains(document.activeElement)
      ? document.activeElement.id
      : "";
    area.innerHTML = html;
    if (tab === "management") filterResources();
    if (focusedId)
      document.getElementById(focusedId)?.focus({ preventScroll: true });
    lastMarkup = html;
  }
  area.setAttribute("aria-busy", "false");
}

function filterResources() {
  const search = document.querySelector("#resource-search");
  if (!search) return;
  search.value = managementSearch;
  const normalize = (value) =>
    value
      .normalize("NFD")
      .replace(/[\u0300-\u036f]/g, "")
      .toLocaleLowerCase("pt-BR");
  const term = normalize(managementSearch.trim());
  let found = false;
  for (const row of document.querySelectorAll(".resource[data-search]")) {
    row.hidden = !normalize(row.dataset.search).includes(term);
    if (!row.hidden) found = true;
  }
  document.querySelector("#no-matches").hidden = found;
}

async function submitForm(form) {
  const formId = form.getAttribute("id");
  const request = Object.fromEntries(new FormData(form));
  if (formId === "authentication") {
    if (registration) await api("users", "POST", request);
    const session = await api("users/login", "POST", {
      email: request.email,
      password: request.password,
    });
    startSession(session);
    return;
  }
  if (formId === "profile") {
    startSession(await api("users/me", "PUT", request));
  } else {
    const endpoints = {
      "new-queue": ["queues", "POST"],
      "new-counter": ["visits/counters", "POST"],
      agent: ["users/agents", "POST"],
      rename: [`queues/${request.queueId}`, "PUT"],
      "rename-counter": [`visits/counters/${request.counterId}`, "PUT"],
      "delete-counter": [`visits/counters/${request.counterId}`, "DELETE"],
      "delete-queue": [`queues/${request.queueId}`, "DELETE"],
    };
    const [path, method] = endpoints[formId];
    await api(path, method, method === "DELETE" ? undefined : request);
    const inDialog = editor.contains(form);
    if (inDialog) editor.close();
    form.reset();
    await refresh();
    if (inDialog && tab === "management")
      document
        .querySelector(`[data-group="${managementGroup}"]`)
        ?.focus({ preventScroll: true });
  }
  const messages = {
    "new-queue": "Fila criada.",
    "new-counter": "Guichê criado.",
    agent: "Atendente cadastrado.",
    "delete-queue": "Fila excluída.",
    "delete-counter": "Guichê excluído.",
    profile: "Perfil atualizado.",
  };
  showNotice(messages[formId] ?? "Alterações salvas.");
}

async function handleAction(button) {
  if (button.dataset.action === "toggle") {
    registration = !registration;
    renderPage();
    return;
  }
  if (button.dataset.issue) {
    const ticket = await api(`queues/${button.dataset.issue}/tickets`, "POST");
    showNotice(`Senha ${ticket.code} retirada.`);
  } else if (button.dataset.action === "callNext") {
    await api("visits/calls", "POST", {
      operationId: crypto.randomUUID(),
      queueId,
      counterId,
    });
  } else if (button.dataset.complete) {
    await api(`visits/${button.dataset.complete}/complete`, "POST");
  }
  await refresh();
}

async function whileSubmitting(button, execute) {
  button.disabled = true;
  button.setAttribute("aria-busy", "true");
  try {
    await execute();
  } catch (error) {
    showError(error);
  } finally {
    button.removeAttribute("aria-busy");
    if (button.isConnected) button.disabled = false;
  }
}

document.addEventListener("submit", (event) => {
  event.preventDefault();
  const form = event.target;
  const submit = form.querySelector('button[type="submit"]');
  if (submit && !submit.disabled)
    whileSubmitting(submit, () => submitForm(form));
});
document.addEventListener(
  "invalid",
  (event) => {
    event.preventDefault();
    const input = event.target;
    if (input !== input.form?.querySelector(":invalid")) return;
    const { valueMissing, typeMismatch, tooShort, tooLong, patternMismatch } =
      input.validity;
    let message = "Confira o valor informado.";
    if (valueMissing) message = "Preencha este campo.";
    else if (typeMismatch) message = "Informe um e-mail válido.";
    else if (tooShort || tooLong)
      message = `Informe de ${input.minLength} a ${input.maxLength} caracteres.`;
    else if (patternMismatch && input.name === "prefix")
      message = invalidPrefixMessage;
    input.focus();
    showError(new RequestError(message));
  },
  true,
);
document.addEventListener("click", (event) => {
  const button = event.target.closest("button");
  if (!button) return;
  if (button.hasAttribute("data-close")) {
    editor.close();
  } else if (button.dataset.action === "password") {
    const input = button.parentElement.querySelector("input");
    const visible = input.type === "password";
    input.type = visible ? "text" : "password";
    button.setAttribute(
      "aria-label",
      visible ? "Ocultar senha" : "Mostrar senha",
    );
    button.setAttribute("aria-pressed", String(visible));
    button.firstElementChild.className = visible
      ? "ph ph-eye-slash"
      : "ph ph-eye";
  } else if (button.dataset.group) {
    managementGroup = button.dataset.group;
    managementSearch = "";
    lastMarkup = management(
      resources.queues,
      resources.counters,
      managementGroup,
    );
    document.querySelector("#area").innerHTML = lastMarkup;
    document
      .querySelector(`[data-group="${managementGroup}"]`)
      .focus({ preventScroll: true });
  } else if (button.dataset.editor) {
    const item = resources[managementGroup].find(
      (item) => item.id === button.dataset.id,
    );
    editor.innerHTML = editorForm(button.dataset.editor, item);
    editor.showModal();
    if (!button.dataset.editor.startsWith("delete"))
      editor.querySelector("input:not([type=hidden])")?.focus();
  } else if (
    button.dataset.action ||
    button.dataset.issue ||
    button.dataset.complete
  ) {
    whileSubmitting(button, () => handleAction(button));
  }
});
content.addEventListener("input", (event) => {
  if (event.target.id === "resource-search") {
    managementSearch = event.target.value;
    filterResources();
  } else if (event.target.form?.id === "profile") {
    event.target.form.querySelector("button").disabled =
      event.target.value.trim() === user.name;
  }
});
document.querySelector(".skip").addEventListener("click", (event) => {
  event.preventDefault();
  document.querySelector("#workspace")?.focus();
});
content.addEventListener("change", (event) => {
  const { id, value } = event.target;
  if (id === "queue") queueId = value;
  else if (id === "counter") counterId = value;
  else if (id === "filter") filter = value;
  else return;
  refresh().catch(showError);
});
signOut.addEventListener("click", endSession);
window.addEventListener("hashchange", () => {
  renderPage();
  document.querySelector("#workspace")?.focus({ preventScroll: true });
  window.scrollTo(0, 0);
});
setInterval(() => {
  if (!document.hidden) scheduleRefresh();
}, 15000);
if (token) {
  try {
    user = await api("users/me");
    connect();
  } catch (error) {
    endSession();
    showError(error);
  }
}
renderPage();
