#!/bin/sh
(
  set -eu
  for service in users queues visits reports notifications; do
    key="$(printf '%s' "$service" | tr '[:lower:]' '[:upper:]')_DB_PASSWORD"
    SERVICE_DB_PASSWORD="$(printenv "$key")"
    export SERVICE_DB_PASSWORD
    psql -X -U "$POSTGRES_USER" -d postgres -v db_name="$service" -v service_role="queue_desk_$service" \
      -f /opt/queue-desk/databases.sql
  done
)
