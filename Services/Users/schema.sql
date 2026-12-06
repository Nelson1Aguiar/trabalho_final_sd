create table if not exists users (
    id uuid primary key default gen_random_uuid(),
    name varchar(80) not null,
    email varchar(254) not null unique,
    password_hash text not null,
    role text not null check (role in ('customer', 'agent', 'manager'))
);
