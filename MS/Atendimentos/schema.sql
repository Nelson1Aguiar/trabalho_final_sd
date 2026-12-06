create table if not exists guiches (
    id uuid primary key default gen_random_uuid(),
    nome varchar(80) not null unique
);
insert into guiches (nome) values ('Guichê 01') on conflict do nothing;
create table if not exists atendimentos (
    id uuid primary key,
    guiche_id uuid not null references guiches,
    guiche varchar(80) not null,
    fila_id uuid not null,
    atendente_id uuid not null,
    atendente varchar(80) not null,
    estado text not null check (estado in ('pendente', 'aberto', 'concluido', 'vazia', 'invalida')),
    criado_em timestamptz not null default clock_timestamp(),
    senha_id uuid unique,
    cliente_id uuid,
    codigo text,
    chamada_em timestamptz,
    concluido_em timestamptz
);
create unique index if not exists ocupacao_guiche on atendimentos (guiche_id) where estado in ('pendente','aberto');
create unique index if not exists ocupacao_atendente on atendimentos (atendente_id) where estado in ('pendente','aberto');
create index if not exists chamadas_pendentes on atendimentos (criado_em) where estado = 'pendente';
create index if not exists historico_atendimentos on atendimentos (chamada_em desc) where senha_id is not null;
