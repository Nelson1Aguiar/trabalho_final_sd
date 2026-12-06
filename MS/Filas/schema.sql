create table if not exists filas (
    id uuid primary key default gen_random_uuid(),
    nome varchar(80) not null,
    prefixo varchar(5) not null unique,
    sequencia integer not null default 0
);
create table if not exists senhas (
    id uuid primary key default gen_random_uuid(),
    fila_id uuid not null references filas,
    usuario_id uuid not null,
    nome_cliente varchar(80) not null,
    numero integer not null,
    codigo text not null,
    emitida_em timestamptz not null default clock_timestamp(),
    chamada_em timestamptz,
    guiche text,
    unique (fila_id, numero)
);
create unique index if not exists espera_por_cliente on senhas (fila_id, usuario_id) where chamada_em is null;
create index if not exists ordem_de_espera on senhas (fila_id, numero) where chamada_em is null;
create index if not exists historico_cliente on senhas (usuario_id, emitida_em desc);
create table if not exists reservas (
    operacao_id uuid primary key,
    fila_id uuid not null,
    senha_id uuid references senhas
);
insert into filas (nome, prefixo) values ('Atendimento geral', 'G') on conflict (prefixo) do nothing;
