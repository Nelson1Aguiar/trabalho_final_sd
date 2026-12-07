\set ON_ERROR_STOP on
\getenv service_password SERVICE_DB_PASSWORD

-- Called by an administrator once per service. A rerun preserves the login password.
select format('create role %I login password %L', :'service_role', :'service_password')
where not exists (select from pg_roles where rolname = :'service_role') \gexec
select format('create database %I', :'db_name')
where not exists (select from pg_database where datname = :'db_name') \gexec

\connect :db_name
begin;
revoke all on database :"db_name" from public;
grant connect, temporary on database :"db_name" to :"service_role";
grant usage, create on schema public to :"service_role";

-- Existing installations created application objects with the bootstrap account.
select format('alter table public.%I owner to %I', relname, :'service_role')
from pg_class where relnamespace = 'public'::regnamespace and relkind = 'r'
  and relname in ('users', 'queues', 'tickets', 'reservations', 'visits', 'counters',
                  'outbox_events', 'report_events', 'application_logs')
  and relowner <> (select oid from pg_roles where rolname = :'service_role') \gexec
select format('alter function public.maintain_record_lifecycle() owner to %I', :'service_role')
where to_regprocedure('public.maintain_record_lifecycle()') is not null \gexec
set local role :"service_role";
\ir application_logs.sql
commit;
