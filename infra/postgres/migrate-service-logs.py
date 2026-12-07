"""Run as a database administrator after all writers use their service database."""

import argparse
import csv
import io
import os
import subprocess


def run(db, sql):
    result = subprocess.run(
        [*command, "-XqAt", "-v", "ON_ERROR_STOP=1", "-d", db],
        input=sql, capture_output=True, encoding="utf-8",
    )
    if result.returncode:
        # COPY diagnostics can contain the original log message.
        raise RuntimeError(f"Migration failed in {db}: {result.stderr.splitlines()[0]}")
    return result.stdout


def move_logs(service, destination):
    moved = 0
    while True:
        output = run(source, f"""
            select row_to_json(l) from public.application_logs l
            where service = '{service}' order by id limit 500;
        """)
        if not output:
            return moved
        rows = output.rstrip("\n").split("\n")
        buffer = io.StringIO()
        csv.writer(buffer, lineterminator="\n").writerows((row,) for row in rows)
        stage = """
            begin;
            create temporary table incoming(payload jsonb) on commit drop;
            copy incoming from stdin with (format csv);
""" + buffer.getvalue() + "\\.\n" + """
            create temporary table batch on commit drop as
            select (jsonb_populate_record(null::public.application_logs, payload)).* from incoming;
        """
        run(destination, stage + """
            insert into public.application_logs select * from batch on conflict (id) do nothing;
            do $$ begin
              if exists (select from batch b left join public.application_logs l using(id)
                         where to_jsonb(l) is distinct from to_jsonb(b)) then
                raise exception 'Destination differs from source';
              end if;
            end $$;
            commit;
        """)
        # A retry after the destination commits verifies the same IDs and contents.
        run(source, stage + """
            delete from public.application_logs l using batch b
            where l.id = b.id and to_jsonb(l) = to_jsonb(b);
            commit;
        """)
        moved += len(rows)


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--compose", action="store_true", help="use psql in the local postgres container")
parser.add_argument("--user", help="database administrator (defaults to PGUSER)")
parser.add_argument("--prefix", default="", help="database name prefix, e.g. vez_")
args = parser.parse_args()
command = ["docker", "compose", "exec", "-T", "postgres", "psql"] if args.compose else [os.getenv("PSQL", "psql")]
if args.user:
    command.extend(["-U", args.user])
source = args.prefix + "reports"

for service, db in [("Users", "users"), ("Queues", "queues"), ("Visits", "visits"),
                    ("Notifications", "notifications"), ("notification-sockets", "notifications")]:
    print(f"{service} -> {args.prefix}{db}: {move_logs(service, args.prefix + db)}", flush=True)

if run(source, "select exists (select from public.application_logs where service = 'API');").strip() == "t":
    run(source, """
        begin;
        set local role queue_desk_reports;
        create table if not exists public.retired_gateway_logs (like public.application_logs including all);
        with archived as (delete from public.application_logs where service = 'API' returning *)
        insert into public.retired_gateway_logs select * from archived;
        commit;
    """)
    print("Historical gateway records archived in the reports database.")
