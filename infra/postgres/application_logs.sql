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
