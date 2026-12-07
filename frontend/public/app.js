import { authentication, dashboard, myTickets, serviceDesk, reports, management, profile } from "./views.js";

const content = document.querySelector("#content");
const signOut = document.querySelector("#signOut");
const notices = document.querySelector("#notices");
let token = sessionStorage.getItem("queue-desk.token");
let user;
let socket;
let registration = false;
let tab = "home";
let queueId,
  counterId,
  filter = "";
let revision = 0;
let lastMarkup = "";
let refreshTimer;
const receivedNotices = new Set();

function showNotice(text, error = false) {
  const notice = document.createElement("p");
  notice.textContent = text;
  notice.className = error ? "error" : "success";
  notices.append(notice);
  setTimeout(() => notice.remove(), 7000);
}

async function api(path, method = "GET", request) {
  const response = await fetch("/api/" + path, {
    method,
    headers: {
      "content-type": "application/json",
      ...(token ? { authorization: `Bearer ${token}` } : {}),
    },
    body: request === undefined ? undefined : JSON.stringify(request),
  });
  if (response.status === 401) {
    if (token) endSession();
    throw new Error(
      path === "users/login"
        ? "Incorrect email or password."
        : "Sign in again to continue.",
    );
  }
  const value = await response.json().catch(() => null);
  if (!response.ok) throw new Error(value?.error ?? "The request could not be completed.");
  return value;
}

function endSession() {
  socket?.disconnect();
  sessionStorage.removeItem("queue-desk.token");
  token = user = null;
  receivedNotices.clear();
  notices.replaceChildren();
  revision++;
  signOut.hidden = true;
  registration = false;
  content.innerHTML = authentication(false);
}

function scheduleRefresh() {
  if (!user || !["home", "counter", "reports"].includes(tab) || refreshTimer) return;
  refreshTimer = setTimeout(() => {
    refreshTimer = null;
    refresh().catch((e) => showNotice(e.message, true));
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
  socket = window.io({ auth: { token }, transports: ["websocket"] });
  for (const event of ["connect", "sync", "queue.updated"]) socket.on(event, scheduleRefresh);
  socket.on("notice", (notice) => {
    if (receivedNotices.has(notice.id)) return;
    receivedNotices.add(notice.id);
    if (receivedNotices.size > 200) receivedNotices.delete(receivedNotices.values().next().value);
    showNotice(notice.text);
  });
}

function renderPage() {
  if (!user) {
    content.innerHTML = authentication(registration);
    return;
  }
  const allowedTabs = ["home", "profile"];
  if (user.role !== "customer") allowedTabs.push("counter", "reports");
  if (user.role === "manager") allowedTabs.push("management");
  const destination = location.hash.slice(1);
  tab = allowedTabs.includes(destination) ? destination : "home";
  signOut.hidden = false;
  lastMarkup = "";
  content.innerHTML = dashboard(user, tab);
  refresh().catch((e) => showNotice(e.message, true));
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
    queueId ??= queues[0]?.id;
    counterId ??= counters[0]?.id;
    const waitingList = queueId ? await api(`queues/${queueId}/waiting`) : [];
    if (requestRevision !== revision) return;
    html = serviceDesk(queues, counters, queueId, counterId, waitingList, history, user.id);
  } else if (tab === "reports") {
    const [queues, report] = await Promise.all([
      api("queues"),
      api("reports" + (filter ? "?queueId=" + filter : "")),
    ]);
    html = reports(queues, filter, report);
  } else if (tab === "management") {
    html = management(await api("queues"));
  } else {
    html = profile(user);
  }
  if (requestRevision !== revision || !area.isConnected) return;
  if (lastMarkup !== html) {
    area.innerHTML = html;
    lastMarkup = html;
  }
  area.setAttribute("aria-busy", "false");
}

async function submitForm(form) {
  const request = Object.fromEntries(new FormData(form));
  if (form.id === "authentication") {
    if (registration) await api("users", "POST", request);
    const session = await api("users/login", "POST", { email: request.email, password: request.password });
    startSession(session);
    return;
  }
  if (form.id === "profile") {
    startSession(await api("users/me", "PUT", request));
  } else {
    const endpoints = {
      "new-queue": ["queues", "POST"],
      "new-counter": ["visits/counters", "POST"],
      agent: ["users/agents", "POST"],
      rename: [`queues/${request.id}`, "PUT"],
    };
    const [path, method] = endpoints[form.id];
    await api(path, method, request);
    form.reset();
    await refresh();
  }
  showNotice("Changes saved.");
}

async function handleAction(button) {
  if (button.dataset.action === "toggle") {
    registration = !registration;
    renderPage();
    return;
  }
  if (button.dataset.issue) {
    await api(`queues/${button.dataset.issue}/tickets`, "POST");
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
  try {
    await execute();
  } catch (error) {
    showNotice(error.message, true);
  } finally {
    if (button.isConnected) button.disabled = false;
  }
}

content.addEventListener("submit", (event) => {
  event.preventDefault();
  const form = event.target;
  whileSubmitting(form.querySelector("button"), () => submitForm(form));
});
content.addEventListener("click", (event) => {
  const button = event.target.closest(
    "button[data-action],button[data-issue],button[data-complete]",
  );
  if (button) whileSubmitting(button, () => handleAction(button));
});
content.addEventListener("change", (event) => {
  const { id, value } = event.target;
  if (id === "queue") queueId = value;
  else if (id === "counter") counterId = value;
  else if (id === "filter") filter = value;
  else return;
  refresh().catch((e) => showNotice(e.message, true));
});
signOut.addEventListener("click", endSession);
window.addEventListener("hashchange", renderPage);
setInterval(() => {
  if (!document.hidden) scheduleRefresh();
}, 15000);
if (token) {
  try {
    user = await api("users/me");
    connect();
  } catch (error) {
    endSession();
    showNotice(error.message, true);
  }
}
renderPage();
