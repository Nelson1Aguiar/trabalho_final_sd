create table if not exists report_events (
    event_id uuid primary key,
    event_type text not null,
    queue_id uuid not null,
    occurred_at timestamptz not null,
    wait_seconds double precision,
    agent_id uuid,
    agent text
);
create index if not exists report_events_by_time on report_events (occurred_at, event_type);
