create table if not exists queues (
    id uuid primary key default gen_random_uuid(),
    name varchar(80) not null,
    prefix varchar(5) not null,
    last_number integer not null default 0,
    created_at timestamptz not null default statement_timestamp(),
    updated_at timestamptz not null default statement_timestamp(),
    deleted_at timestamptz
);

create or replace trigger queues_lifecycle
before update or delete on queues
for each row execute function maintain_record_lifecycle('id');

create unique index if not exists active_queue_prefix on queues (prefix) where deleted_at is null;

create table if not exists tickets (
    id uuid primary key default gen_random_uuid(),
    queue_id uuid not null references queues,
    user_id uuid not null,
    customer_name varchar(80) not null,
    number integer not null,
    code text not null,
    issued_at timestamptz not null default clock_timestamp(),
    called_at timestamptz,
    counter text,
    created_at timestamptz not null default statement_timestamp(),
    updated_at timestamptz not null default statement_timestamp(),
    deleted_at timestamptz,
    unique (queue_id, number)
);

create or replace trigger tickets_lifecycle
before update or delete on tickets
for each row execute function maintain_record_lifecycle('id');

create unique index if not exists waiting_ticket_per_customer on tickets (queue_id, user_id)
    where called_at is null and deleted_at is null;
create index if not exists queue_wait_order on tickets (queue_id, number)
    where called_at is null and deleted_at is null;
create index if not exists customer_ticket_history on tickets (user_id, issued_at desc) where deleted_at is null;

create table if not exists reservations (
    operation_id uuid primary key,
    queue_id uuid not null references queues,
    ticket_id uuid references tickets,
    created_at timestamptz not null default statement_timestamp(),
    updated_at timestamptz not null default statement_timestamp(),
    deleted_at timestamptz
);

create or replace trigger reservations_lifecycle
before update or delete on reservations
for each row execute function maintain_record_lifecycle('operation_id');

insert into queues (name, prefix)
select 'Atendimento geral', 'G' where not exists (select 1 from queues where prefix = 'G');
