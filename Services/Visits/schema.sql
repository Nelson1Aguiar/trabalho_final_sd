create table if not exists counters (
    id uuid primary key default gen_random_uuid(),
    name varchar(80) not null,
    created_at timestamptz not null default statement_timestamp(),
    updated_at timestamptz not null default statement_timestamp(),
    deleted_at timestamptz
);

create or replace trigger counters_lifecycle
before update or delete on counters
for each row execute function maintain_record_lifecycle('id');

create unique index if not exists active_counter_name on counters (name) where deleted_at is null;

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
    ticket_id uuid unique,
    customer_id uuid,
    code text,
    called_at timestamptz,
    completed_at timestamptz,
    created_at timestamptz not null default statement_timestamp(),
    updated_at timestamptz not null default statement_timestamp(),
    deleted_at timestamptz
);

create or replace trigger visits_lifecycle
before update or delete on visits
for each row execute function maintain_record_lifecycle('id');

create unique index if not exists active_visit_per_counter on visits (counter_id)
    where deleted_at is null and status in ('pending', 'open');
create unique index if not exists active_visit_per_agent on visits (agent_id)
    where deleted_at is null and status in ('pending', 'open');
create index if not exists pending_visits on visits (created_at) where deleted_at is null and status = 'pending';
create index if not exists visit_history on visits (created_at desc) where deleted_at is null;
