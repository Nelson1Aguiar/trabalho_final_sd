\set ON_ERROR_STOP on

\connect users
begin;
do $$
declare
    account users;
    saved users;
begin
    insert into users (name, email, password_hash, role)
    values ('Test user', gen_random_uuid() || '@example.test', 'test-hash', 'customer')
    returning * into account;
    assert account.created_at = account.updated_at and account.deleted_at is null;

    update users set name = 'Updated user', created_at = '-infinity' where id = account.id
    returning * into saved;
    assert saved.created_at = account.created_at and saved.updated_at > account.updated_at;

    delete from users where id = account.id;
    select * into strict saved from users where id = account.id;
    assert saved.deleted_at is not null and saved.updated_at >= saved.deleted_at;

    delete from users where id = account.id;
    assert (select deleted_at = saved.deleted_at from users where id = account.id);
    insert into users (name, email, password_hash, role)
    values ('Replacement user', account.email, 'test-hash', 'customer');
end $$;
rollback;

\connect queues
begin;
do $$
declare
    queue_key uuid;
    customer_key uuid := gen_random_uuid();
    ticket_key uuid;
    operation_key uuid := gen_random_uuid();
    event_key bigint;
begin
    insert into queues (name, prefix) values ('Test queue', 'TEST1') returning id into queue_key;
    insert into tickets (queue_id, user_id, customer_name, number, code)
    values (queue_key, customer_key, 'Test user', 1, 'TEST1-001') returning id into ticket_key;
    insert into reservations (operation_id, queue_id, ticket_id) values (operation_key, queue_key, ticket_key);
    delete from reservations where operation_id = operation_key;
    assert exists (select 1 from reservations where operation_id = operation_key and deleted_at is not null);

    delete from tickets where id = ticket_key;
    insert into tickets (queue_id, user_id, customer_name, number, code)
    values (queue_key, customer_key, 'Test user', 2, 'TEST1-002');
    assert (select count(*) = 1 from tickets where queue_id = queue_key and deleted_at is null);
    delete from queues where id = queue_key;
    assert exists (select 1 from queues where id = queue_key and deleted_at is not null);

    insert into outbox_events (content) values ('{}') returning sequence_id into event_key;
    delete from outbox_events where sequence_id = event_key;
    assert exists (select 1 from outbox_events where sequence_id = event_key and deleted_at is not null);
end $$;
rollback;

\connect visits
begin;
do $$
declare
    counter_key uuid;
    agent_key uuid := gen_random_uuid();
    queue_key uuid := gen_random_uuid();
    visit_key uuid := gen_random_uuid();
begin
    insert into counters (name) values (gen_random_uuid()::text) returning id into counter_key;
    insert into visits (id, counter_id, counter, queue_id, agent_id, agent, status)
    values (visit_key, counter_key, 'Test counter', queue_key, agent_key, 'Test agent', 'open');
    delete from visits where id = visit_key;
    assert exists (select 1 from visits where id = visit_key and deleted_at is not null);
    insert into visits (id, counter_id, counter, queue_id, agent_id, agent, status)
    values (gen_random_uuid(), counter_key, 'Test counter', queue_key, agent_key, 'Test agent', 'pending');
    delete from counters where id = counter_key;
    assert exists (select 1 from counters where id = counter_key and deleted_at is not null);
end $$;
rollback;

\connect reports
begin;
do $$
declare
    event_key uuid := gen_random_uuid();
    queue_key uuid := gen_random_uuid();
begin
    insert into report_events (event_id, event_type, queue_id, occurred_at)
    values (event_key, 'ticket.issued', queue_key, now());
    delete from report_events where event_id = event_key;
    insert into report_events (event_id, event_type, queue_id, occurred_at)
    values (event_key, 'ticket.issued', queue_key, now()) on conflict (event_id) do nothing;
    assert exists (select 1 from report_events where event_id = event_key and deleted_at is not null);
end $$;
rollback;

\connect notifications
do $$
declare
    source text;
    target text;
    services constant text[] := array['users', 'queues', 'visits', 'reports', 'notifications'];
begin
    assert to_regclass('public.application_logs') is not null;
    foreach source in array services loop
        foreach target in array services loop
            assert has_database_privilege('queue_desk_' || source, target, 'CONNECT') = (source = target),
                format('Unexpected CONNECT permission from %s to %s', source, target);
        end loop;
    end loop;
end $$;
