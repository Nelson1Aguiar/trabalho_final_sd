\set ON_ERROR_STOP on

\connect users
begin;
select to_regclass('public.usuarios') is not null as needs_upgrade \gset
\if :needs_upgrade
alter table usuarios rename to users;
alter table users rename column nome to name;
alter table users rename column papel to role;
alter table users rename column senha_hash to password_hash;
alter table users drop constraint usuarios_papel_check;
update users set role = case role
    when 'cliente' then 'customer' when 'atendente' then 'agent' when 'gestor' then 'manager' end;
alter table users add check (role in ('customer', 'agent', 'manager'));
\endif
commit;

\connect queues
begin;
select to_regclass('public.filas') is not null as needs_upgrade \gset
\if :needs_upgrade
alter table filas rename to queues;
alter table queues rename column nome to name;
alter table queues rename column prefixo to prefix;
alter table queues rename column sequencia to last_number;
alter table senhas rename to tickets;
alter table tickets rename column fila_id to queue_id;
alter table tickets rename column usuario_id to user_id;
alter table tickets rename column nome_cliente to customer_name;
alter table tickets rename column numero to number;
alter table tickets rename column codigo to code;
alter table tickets rename column emitida_em to issued_at;
alter table tickets rename column chamada_em to called_at;
alter table tickets rename column guiche to counter;
alter table reservas rename to reservations;
alter table reservations rename column operacao_id to operation_id;
alter table reservations rename column fila_id to queue_id;
alter table reservations rename column senha_id to ticket_id;
alter index espera_por_cliente rename to waiting_ticket_per_customer;
alter index ordem_de_espera rename to queue_wait_order;
alter index historico_cliente rename to customer_ticket_history;
\ir migrate-outbox.sql
\endif
commit;

\connect visits
begin;
select to_regclass('public.atendimentos') is not null as needs_upgrade \gset
\if :needs_upgrade
alter table guiches rename to counters;
alter table counters rename column nome to name;
alter table atendimentos rename to visits;
alter table visits rename column guiche_id to counter_id;
alter table visits rename column guiche to counter;
alter table visits rename column fila_id to queue_id;
alter table visits rename column atendente_id to agent_id;
alter table visits rename column atendente to agent;
alter table visits rename column estado to status;
alter table visits rename column criado_em to created_at;
alter table visits rename column senha_id to ticket_id;
alter table visits rename column cliente_id to customer_id;
alter table visits rename column codigo to code;
alter table visits rename column chamada_em to called_at;
alter table visits rename column concluido_em to completed_at;
alter table visits drop constraint atendimentos_estado_check;
drop index ocupacao_guiche, ocupacao_atendente, chamadas_pendentes;
update visits set status = case status
    when 'pendente' then 'pending' when 'aberto' then 'open' when 'concluido' then 'completed'
    when 'vazia' then 'empty' when 'invalida' then 'invalid' end;
alter table visits add check (status in ('pending', 'open', 'completed', 'empty', 'invalid'));
create unique index active_visit_per_counter on visits (counter_id) where status in ('pending', 'open');
create unique index active_visit_per_agent on visits (agent_id) where status in ('pending', 'open');
create index pending_visits on visits (created_at) where status = 'pending';
alter index historico_atendimentos rename to visit_history;
\ir migrate-outbox.sql
\endif
commit;

\connect reports
begin;
select to_regclass('public.fatos') is not null as needs_upgrade \gset
\if :needs_upgrade
alter table fatos rename to report_events;
alter table report_events rename column evento_id to event_id;
alter table report_events rename column tipo to event_type;
alter table report_events rename column fila_id to queue_id;
alter table report_events rename column em to occurred_at;
alter table report_events rename column espera_segundos to wait_seconds;
alter table report_events rename column atendente_id to agent_id;
alter table report_events rename column atendente to agent;
update report_events set event_type = case event_type
    when 'senha.emitida' then 'ticket.issued' when 'atendimento.iniciado' then 'visit.started'
    when 'atendimento.concluido' then 'visit.completed' end;
alter index fatos_periodo rename to report_events_by_time;
\endif
commit;
