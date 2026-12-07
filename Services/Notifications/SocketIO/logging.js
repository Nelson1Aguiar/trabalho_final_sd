import pg from "pg";
﻿import { randomUUID } from "node:crypto";
import { setTimeout as delay } from "node:timers/promises";

export function createLogger(settings = {}) {
  const pool = new pg.Pool({
    host: process.env.Postgres__Host ?? settings.Host,
    port: Number(process.env.Postgres__Port ?? settings.Port),
    database: process.env.Postgres__Database ?? settings.Database,
    user: process.env.Postgres__Username ?? settings.Username,
    password: process.env.Postgres__Password ?? settings.Password,
    max: 2, connectionTimeoutMillis: 4000,
  });
  pool.on("error", error => output(entry("error", "Idle log database connection failed", error)));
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
        await pool.query(`
          insert into application_logs (id, occurred_at, service, category, level, message, exception_type)
          select id, timestamp, service, category, level, message, "exceptionType"
          from jsonb_to_recordset($1::jsonb) as log(id uuid, timestamp timestamptz, service text,
            category text, level text, message text, "exceptionType" text)
          on conflict (id) do nothing
        `, [JSON.stringify(batch)]);
        pending.splice(0, batch.length);
        failures = 0;
        if (dropped) {
          const warning = entry("warn", `Database log queue overflow: ${dropped} entries`);
          dropped = 0;
          output(warning);
          pending.push(warning);
        }
      } catch (error) {
        if (++failures === 1) output(entry("error", "Log database unavailable; retrying batch", error));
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
