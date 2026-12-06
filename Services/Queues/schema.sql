create table if not exists queues (
    id uuid primary key default gen_random_uuid(),
    name varchar(80) not null,
    prefix varchar(5) not null unique,
    last_number integer not null default 0
);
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
    unique (queue_id, number)
);
create unique index if not exists waiting_ticket_per_customer on tickets (queue_id, user_id) where called_at is null;
create index if not exists queue_wait_order on tickets (queue_id, number) where called_at is null;
create index if not exists customer_ticket_history on tickets (user_id, issued_at desc);
create table if not exists reservations (
    operation_id uuid primary key,
    queue_id uuid not null,
    ticket_id uuid references tickets
);
insert into queues (name, prefix) values ('General service', 'G') on conflict (prefix) do nothing;
