create table if not exists users (
    id uuid primary key default gen_random_uuid(),
    name varchar(80) not null,
    email varchar(254) not null,
    password_hash text not null,
    role text not null check (role in ('customer', 'agent', 'manager')),
    created_at timestamptz not null default statement_timestamp(),
    updated_at timestamptz not null default statement_timestamp(),
    deleted_at timestamptz
);

create or replace trigger users_lifecycle
before update or delete on users
for each row execute function maintain_record_lifecycle('id');

create unique index if not exists active_user_email on users (email) where deleted_at is null;
