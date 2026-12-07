import assert from "node:assert/strict";
import { randomInt, randomUUID } from "node:crypto";
import { setTimeout as delay } from "node:timers/promises";
import test from "node:test";
import { io } from "socket.io-client";
import { apiUrl, loadEndpoints } from "../public/endpoints.js";

const base = process.env.BASE_URL ?? "http://127.0.0.1:8080";
const endpoints = await loadEndpoints(base);
const password = "Integration-test-2026";
const suffix = randomUUID().slice(0, 8);

async function request(path, { token, method = "GET", payload, status = 200 } = {}) {
  const response = await fetch(apiUrl(endpoints, path), {
    method,
    headers: {
      "content-type": "application/json",
      ...(token && { authorization: "Bearer " + token }),
    },
    body: payload && JSON.stringify(payload),
    signal: AbortSignal.timeout(15000),
  });
  const body = await response.text();
  assert.equal(response.status, status, method + " " + path + " " + body.slice(0, 500));
  return body ? JSON.parse(body) : null;
}

async function login(email, password) {
  const { token } = await request("users/login", {
    method: "POST",
    payload: { email, password },
  });
  return token;
}

async function createAccount(name, manager) {
  const email = name + "-" + suffix + "@test.local";
  await request(manager ? "users/agents" : "users", {
    method: "POST",
    token: manager,
    payload: { name, email, password },
    status: 201,
  });
  return login(email, password);
}

async function waitUntil(readValue, ready) {
  const deadline = Date.now() + 15000;
  do {
    const value = await readValue();
    if (ready(value)) return value;
    await delay(150);
  } while (Date.now() < deadline);
  assert.fail("The expected condition was not met within 15 seconds.");
}

async function listenForNotices(t, token) {
  const socket = io(endpoints.notifications, {
    extraHeaders: { Origin: new URL(base).origin },
    auth: { token },
    transports: ["websocket"],
    reconnection: false,
    autoConnect: false,
  });
  t.after(() => socket.close());
  const notices = [];
  socket.on("notice", (notice) => notices.push(notice.text));
  await new Promise((resolve, reject) => {
    socket.once("connect", resolve);
    socket.once("connect_error", reject);
    socket.connect();
  });
  return notices;
}

test("direct service origins accept the frontend preflight", async () => {
  const origin = new URL(base).origin;
  assert.equal(new Set([origin, ...Object.values(endpoints)]).size, 6);
  for (const service of ["users", "queues", "visits", "reports"]) {
    const response = await fetch(apiUrl(endpoints, service), {
      method: "OPTIONS",
      headers: { Origin: origin, "Access-Control-Request-Method": "POST",
        "Access-Control-Request-Headers": "authorization,content-type" },
    });
    assert.equal(response.status, 204, service);
    assert.equal(response.headers.get("access-control-allow-origin"), origin, service);
    assert.match(response.headers.get("access-control-allow-headers"), /authorization/i);
  }
});

test(
  "FIFO ordering, concurrent calls, private notices and reporting",
  { timeout: 60000 },
  async (t) => {
    const managerEmail = process.env.ADMIN_EMAIL ?? "manager@queue.local";
    await request("users/login", {
      method: "POST",
      payload: { email: managerEmail, password: randomUUID() },
      status: 401,
    });
    const manager = await login(
      managerEmail,
      process.env.ADMIN_PASSWORD ?? "Manager-local-2026",
    );
    const [ana, bia, luiz, caio] = await Promise.all([
      createAccount("Ana"),
      createAccount("Bia"),
      createAccount("Luiz", manager),
      createAccount("Caio", manager),
    ]);
    const [anaNotices, biaNotices] = await Promise.all([listenForNotices(t, ana), listenForNotices(t, bia)]);
    const profile = await request("users/me", { token: ana });
    assert.equal(profile.role, "customer");
    const updated = await request("users/me", { token: ana, method: "PUT", payload: { name: "Ana Smith" } });
    assert.equal(updated.user.name, "Ana Smith");
    const letters = Array.from({ length: 4 }, () => String.fromCharCode(97 + randomInt(26))).join("");
    const prefix = letters + randomInt(10);
    for (const invalidPrefix of ["ABC-1", "FILA20"]) {
      const error = await request("queues", {
        token: manager,
        method: "POST",
        payload: { name: "Test " + suffix, prefix: invalidPrefix },
        status: 400,
      });
      assert.equal(error.code, "invalid_prefix");
    }
    const { id: queueId } = await request("queues", {
      token: manager,
      method: "POST",
      payload: { name: "Test " + suffix, prefix },
      status: 201,
    });
    const duplicate = await request("queues", {
      token: manager,
      method: "POST",
      payload: { name: "Test " + suffix, prefix: prefix.toUpperCase() },
      status: 409,
    });
    assert.equal(duplicate.code, "prefix_taken");
    async function createCounter(name) {
      const { id } = await request("visits/counters", {
        token: manager,
        method: "POST",
        payload: { name: name + " " + suffix },
        status: 201,
      });
      return id;
    }
    const queueName = "Renamed " + suffix;
    await request(`queues/${queueId}`, { token: manager, method: "PUT", payload: { name: queueName }, status: 204 });
    assert.equal((await request("queues", { token: manager })).find((queue) => queue.id === queueId).name, queueName);
    assert.equal((await request("reports?queueId=" + queueId, { token: manager })).totals.averageWaitSeconds, null);
    const [firstCounter, secondCounter] = await Promise.all([createCounter("Counter A"), createCounter("Counter B")]);
    const counterPath = `visits/counters/${firstCounter}`;
    const renamed = { name: "Desk " + suffix };
    for (const token of [ana, luiz]) {
      await request(counterPath, { token, method: "PUT", payload: renamed, status: 403 });
      await request(counterPath, { token, method: "DELETE", status: 403 });
      await request(`queues/${queueId}`, { token, method: "DELETE", status: 403 });
    }
    await request(counterPath, { token: manager, method: "PUT", payload: renamed, status: 204 });
    await request(counterPath, { token: manager, method: "PUT", payload: { name: "Counter B " + suffix }, status: 409 });
    assert.equal((await request("visits/counters", { token: luiz })).find(c => c.id === firstCounter).name, renamed.name);
    const unused = await request("queues", { token: manager, method: "POST",
      payload: { name: "Unused " + suffix, prefix: prefix.slice(0, 4) }, status: 201 });
    assert.ok((await request("queues", { token: manager })).find(q => q.id === unused.id).canDelete);
    await request(`queues/${unused.id}`, { token: manager, method: "DELETE", status: 204 });
    await request(`queues/${unused.id}/tickets`, { token: ana, method: "POST", status: 404 });
    const issue = (token, status = 201) =>
      request(`queues/${queueId}/tickets`, { token, method: "POST", status });
    const callNext = (token, dispatchRequest, status = 200) =>
      request("visits/calls", { token, method: "POST", payload: dispatchRequest, status });
    const complete = (token, id, status = 200) =>
      request(`visits/${id}/complete`, { token, method: "POST", status });

    await request("reports", { token: ana, status: 403 });
    await request("visits/counters", { status: 401 });
    const firstTicket = await issue(ana);
    await request(`queues/${queueId}`, { token: manager, method: "DELETE", status: 409 });
    assert.equal(firstTicket.code, `${prefix.toUpperCase()}-001`);
    assert.equal((await issue(ana, 200)).id, firstTicket.id);
    const secondTicket = await issue(bia);
    const waiting = await request(`queues/${queueId}/waiting`, { token: manager });
    assert.equal(waiting.length, 2);
    assert.equal(waiting[0].code, firstTicket.code);
    assert.equal((await request("queues/my-tickets", { token: bia }))[0].position, 2);

    const first = { queueId, counterId: firstCounter, operationId: randomUUID() };
    const [open, replay] = await Promise.all([callNext(luiz, first), callNext(luiz, first)]);
    assert.equal(open.ticketId, firstTicket.id);
    assert.equal(replay.id, open.id);
    await callNext(caio, { queueId, counterId: firstCounter, operationId: randomUUID() }, 409);
    await waitUntil(
      () => anaNotices,
      (list) => list.some((text) => text.includes(`Senha ${firstTicket.code}, dirija-se`)),
    );
    await waitUntil(
      () => biaNotices,
      (list) => list.some((text) => text.includes("próxima da fila")),
    );
    assert.ok(!biaNotices.some((text) => text.includes(firstTicket.code)));
    assert.equal((await request("queues/my-tickets", { token: bia }))[0].position, 1);
    await complete(caio, open.id, 404);
    await complete(luiz, open.id);
    await complete(luiz, open.id);
    const thirdTicket = await issue(ana);
    const visits = await Promise.all([
      callNext(luiz, { queueId, counterId: firstCounter, operationId: randomUUID() }),
      callNext(caio, { queueId, counterId: secondCounter, operationId: randomUUID() }),
    ]);
    assert.equal(new Set(visits.map((a) => a.ticketId)).size, 2);
    assert.ok(visits.some((a) => a.ticketId === thirdTicket.id));
    await Promise.all([complete(luiz, visits[0].id), complete(caio, visits[1].id)]);
    await callNext(luiz, { queueId, counterId: firstCounter, operationId: randomUUID() }, 409);

    const result = await waitUntil(
      () => request("reports?queueId=" + queueId, { token: manager }),
      (r) => r.totals.completed === 3 && r.totals.called === 3 && r.totals.issued === 3,
    );
    const issuedAtByTicket = new Map(
      [firstTicket, secondTicket, thirdTicket].map((ticket) => [ticket.id, Date.parse(ticket.issuedAt)]),
    );
    const calls = [open, ...visits];
    const totalWaitMs = calls.reduce(
      (sum, visit) => sum + Date.parse(visit.calledAt) - issuedAtByTicket.get(visit.ticketId),
      0,
    );
    const expectedWaitSeconds = totalWaitMs / calls.length / 1000;
    assert.notEqual(result.totals.averageWaitSeconds, null);
    assert.ok(Math.abs(result.totals.averageWaitSeconds - expectedWaitSeconds) < 0.001);
    assert.deepEqual(
      result.staff.map((p) => p.completed),
      [2, 1],
    );
    const history = await request("visits", { token: bia });
    assert.equal(history.length, 1);
    assert.equal(history[0].status, "completed");
    const used = (await request("queues", { token: manager })).find(q => q.id === queueId);
    assert.equal(used.waiting, 0);
    assert.equal(used.canDelete, false);
    const denied = await request(`queues/${queueId}`, { token: manager, method: "DELETE", status: 409 });
    assert.equal(denied.code, "queue_has_tickets");
    await request(counterPath, { token: manager, method: "DELETE", status: 204 });
    assert.ok(!(await request("visits/counters", { token: luiz })).some(c => c.id === firstCounter));
    assert.ok((await request("visits", { token: luiz })).some(v => v.counter === renamed.name));
  },
);
