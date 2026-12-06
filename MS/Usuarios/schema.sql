create table if not exists usuarios (
    id uuid primary key default gen_random_uuid(),
    nome varchar(80) not null,
    email varchar(254) not null unique,
    senha_hash text not null,
    papel text not null check (papel in ('cliente', 'atendente', 'gestor'))
);
