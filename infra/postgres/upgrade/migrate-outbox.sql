do $$
begin
    if exists (select 1 from eventos_pendentes) then
        raise exception 'The source outbox must be drained before creating the backup.';
    end if;
end $$;

alter table eventos_pendentes rename to outbox_events;
alter table outbox_events rename column ordem to sequence_id;
alter table outbox_events rename column conteudo to content;
