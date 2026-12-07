import { randomUUID } from "node:crypto";
import { setTimeout as delay } from "node:timers/promises";

export function createLogger(settings = {}) {
  const endpoint = process.env.Observability__Endpoint ?? settings.Endpoint ?? "http://reports:8080/internal/logs";
  const key = process.env.Observability__Key ?? settings.Key ?? "local-example-log-key";
  const pending = [];
  let delivery;
  let dropped = 0;

  function entry(level, message, error) {
    return {
      id: randomUUID(), timestamp: new Date().toISOString(), service: "notification-sockets",
      category: "Socket.IO", level, message, exceptionType: error?.name,
    };
  }

  function output(event) {
    const stream = ["critical", "error"].includes(event.level) ? process.stderr : process.stdout;
    stream.write(JSON.stringify(event) + "\n");
  }

  async function flush() {
    let failures = 0;
    while (pending.length) {
      const batch = pending.slice(0, 64);
      try {
        const response = await fetch(endpoint, {
          method: "POST", headers: { "content-type": "application/json", "X-Log-Key": key },
          body: JSON.stringify(batch), signal: AbortSignal.timeout(4000),
        });
        await response.body?.cancel();
        if ([400, 413, 415].includes(response.status)) {
          output(entry("error", `Collector rejected ${batch.length} log entries (HTTP ${response.status})`));
          pending.splice(0, batch.length);
          continue;
        }
        if (!response.ok) throw new Error("Collector unavailable");
        pending.splice(0, batch.length);
        failures = 0;
        if (dropped) {
          const warning = entry("warn", `Database log queue overflow: ${dropped} entries`);
          dropped = 0;
          output(warning);
          pending.push(warning);
        }
      } catch (error) {
        if (++failures === 1) output(entry("error", "Log collector unavailable; retrying batch", error));
        await delay(Math.min(failures, 10) * 1000);
      }
    }
    delivery = undefined;
  }

  return (level, message, error) => {
    const event = entry(level, message, error);
    output(event);
    if (pending.length >= 2048) { dropped++; return; }
    pending.push(event);
    delivery ??= flush();
    return delivery;
  };
}
