create table if not exists fatos (
    evento_id uuid primary key,
    tipo text not null,
    fila_id uuid not null,
    em timestamptz not null,
    espera_segundos double precision,
    atendente_id uuid,
    atendente text
);
create index if not exists fatos_periodo on fatos (em, tipo);
