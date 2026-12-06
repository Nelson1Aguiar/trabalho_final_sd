create table if not exists counters (
    id uuid primary key default gen_random_uuid(),
    name varchar(80) not null unique
);
insert into counters (name)
select 'Counter 01' where not exists (select 1 from counters);
create table if not exists visits (
    id uuid primary key,
    counter_id uuid not null references counters,
    counter varchar(80) not null,
    queue_id uuid not null,
    agent_id uuid not null,
    agent varchar(80) not null,
    status text not null check (status in ('pending', 'open', 'completed', 'empty', 'invalid')),
    created_at timestamptz not null default clock_timestamp(),
    ticket_id uuid unique,
    customer_id uuid,
    code text,
    called_at timestamptz,
    completed_at timestamptz
);
create unique index if not exists active_visit_per_counter on visits (counter_id) where status in ('pending','open');
create unique index if not exists active_visit_per_agent on visits (agent_id) where status in ('pending','open');
create index if not exists pending_visits on visits (created_at) where status = 'pending';
create index if not exists visit_history on visits (called_at desc) where ticket_id is not null;
