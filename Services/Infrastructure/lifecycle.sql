create or replace function maintain_record_lifecycle() returns trigger
language plpgsql as $$
begin
    if tg_op = 'DELETE' then
        if old.deleted_at is null then
            execute format('update %I.%I set deleted_at = clock_timestamp() where %I = ($1).%I',
                tg_table_schema, tg_table_name, tg_argv[0], tg_argv[0]) using old;
        end if;
        return null;
    end if;

    new.created_at := old.created_at;
    new.updated_at := clock_timestamp();
    return new;
end;
$$;
