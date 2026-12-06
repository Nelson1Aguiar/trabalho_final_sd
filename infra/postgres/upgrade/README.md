# Upgrade an existing installation

The English API changes route segments, JSON fields, JWT role values, gRPC method names and message contracts. Upgrade the services and clients together. Users sign in again after the switch. The new Compose volume keys are `data` and `messages`.

Use a separate Compose project for the upgrade. The steps below restore backups into fresh databases, keeping the original volumes available for rollback. Run the PowerShell commands from the repository root. Replace the example source container names if your project name differs.

1. Put the old gateway into maintenance by stopping incoming traffic. Keep the workers running until pending reservations, both outboxes and the broker queues drain. With the original deployment, these checks should report zero pending rows and zero ready or unacknowledged messages.

   ```powershell
   docker exec vez-postgres-1 psql -U plataforma -d atendimentos -c "select count(*) from atendimentos where estado = 'pendente'"
   foreach ($db in 'filas', 'atendimentos') {
       docker exec vez-postgres-1 psql -U plataforma -d $db -c 'select count(*) from eventos_pendentes'
   }
   docker exec vez-rabbitmq-1 rabbitmqctl list_queues name messages_ready messages_unacknowledged
   ```

2. Prepare the per-service files described in the [project README](../../../README.md#configuration-by-service). Set the existing manager email and password in the private Users JSON under `InitialManager`. Include `-f compose.yaml -f compose.settings.yaml` for the target deployment when using private JSON files. Start only PostgreSQL in the new project. The target databases must be empty. Choose a protected backup directory outside the repository.

   ```powershell
   $env:COMPOSE_PROJECT_NAME = 'vez-upgrade'
   docker compose up -d --build --wait postgres
   $target = docker compose ps -q postgres
   $source = 'vez-postgres-1'
   $backupDir = Read-Host 'Full path for the database backups'
   New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
   $databases = @{ usuarios = 'users'; filas = 'queues'; atendimentos = 'visits'; relatorios = 'reports' }
   foreach ($oldName in $databases.Keys) {
       $archive = "$oldName.dump"
       $localFile = Join-Path $backupDir $archive
       docker exec $source pg_dump -U plataforma -Fc -d $oldName -f "/tmp/$archive"
       if ($LASTEXITCODE) { throw "Backup failed for $oldName" }
       docker cp "${source}:/tmp/$archive" $localFile
       if ($LASTEXITCODE) { throw "Backup copy failed for $oldName" }
       docker cp $localFile "${target}:/tmp/$archive"
       if ($LASTEXITCODE) { throw "Archive upload failed for $oldName" }
       docker exec $target pg_restore -U platform --no-owner --no-acl --single-transaction -d $databases[$oldName] "/tmp/$archive"
       if ($LASTEXITCODE) { throw "Restore failed for $oldName" }
   }
   ```

3. Translate the restored schemas and domain values. Each database migrates in its own transaction. The script can resume after an interrupted migration. Account IDs, password hashes, customer names, queue positions, reservation IDs and history are preserved.

   ```powershell
   docker cp infra/postgres/upgrade "${target}:/tmp/queue-upgrade"
   docker exec $target psql -X -U platform -d postgres -f /tmp/queue-upgrade/migrate.sql
   ```

4. After the migration succeeds, start the full new project on an available port. Verify an existing login, queues, ticket history and report totals against the original installation before directing traffic to the new gateway. Use the same Compose project name for subsequent commands.

   ```powershell
   $env:PORT = '8081'
   docker compose up --build -d
   ```

For environments that require the local CA certificate, add `-f compose.yaml -f compose.ca.yaml` to the Compose build commands. During verification, the source installation remains the rollback point. Once clients can write to the new installation, rolling back also requires reconciling those writes.
