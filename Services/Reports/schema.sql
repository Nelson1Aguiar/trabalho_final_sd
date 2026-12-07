create table if not exists report_events (
    event_id uuid primary key,
    event_type text not null,
    queue_id uuid not null,
    occurred_at timestamptz not null,
    wait_seconds double precision,
    agent_id uuid,
    agent text,
    created_at timestamptz not null default statement_timestamp(),
    updated_at timestamptz not null default statement_timestamp(),
    deleted_at timestamptz
);

create or replace trigger report_events_lifecycle
before update or delete on report_events
for each row execute function maintain_record_lifecycle('event_id');

create index if not exists report_events_by_queue on report_events (queue_id, event_type) where deleted_at is null;

create table if not exists application_logs (
    id uuid primary key,
    occurred_at timestamptz not null,
    service text not null,
    level text not null check (level in ('info', 'warn', 'error', 'critical')),
    category text not null,
    message text not null,
    trace_id text,
    exception_type text,
    method text,
    route text,
    status integer,
    duration_ms double precision
);

create index if not exists application_logs_service_time on application_logs (service, occurred_at desc);
create index if not exists application_logs_trace on application_logs (trace_id) where trace_id is not null;
create index if not exists application_logs_time on application_logs (occurred_at);
