# Queue Desk · Distributed queue management

Customers take a ticket, track their place in line and receive a private notice when an agent calls them. Agents serve customers at counters. Managers can also create queues, register agents and review wait times and completed visits.

## Run locally

From a clean checkout with Docker and Compose 2.24 or newer:

```sh
docker compose up --build -d
```

Open [Queue Desk](http://localhost:8080) and use **Criar conta** for a customer account. The example manager is `manager@queue.local` with password `Manager-local-2026`. A fresh installation creates the **Atendimento geral** queue and **Guichê 01**. Compose publishes the frontend on loopback. The browser sends requests to each service on its own origin. Named volumes preserve PostgreSQL and RabbitMQ data.

The service schemas initialize empty databases. To try this baseline alongside an older deployment, choose a separate Compose project and a free port. Existing PostgreSQL volumes require the schema version they were created with.

### Configuration by service

Each executable .NET project includes a tracked `appsettings.json` with working **local examples**. A fresh checkout runs with these files.

Four services expose REST endpoints and own business databases. Each service writes logs to its own PostgreSQL database. The notification worker and its Socket.IO transport share the notifications database.

| Component and example | PostgreSQL database | Other settings | Private JSON filename |
| --- | --- | --- | --- |
| [Users](Services/Users/appsettings.json) | `users` | JWT signing key and initial manager account | `users.json` |
| [Queues](Services/Queues/appsettings.json) | `queues` | RabbitMQ, JWT verification and REST/gRPC listen ports | `queues.json` |
| [Visits](Services/Visits/appsettings.json) | `visits` | RabbitMQ, JWT verification and the Queues gRPC address | `visits.json` |
| [Reports](Services/Reports/appsettings.json) | `reports` | RabbitMQ and JWT verification | `reports.json` |
| [Notifications worker](Services/Notifications/appsettings.json) | `notifications` | RabbitMQ | `notifications.json` |
| [Notifications Socket.IO adapter](Services/Notifications/SocketIO/settings.json) | `notifications` | RabbitMQ and JWT verification | `notification-sockets.json` |
| Frontend | — | Public service origins in `/config/endpoints.json`, generated at container startup | — |

To point a service at your PostgreSQL server, fill in `Host`, `Port`, `Database`, `Username` and `Password` under `Postgres` in that service's private JSON. The local Compose example uses one PostgreSQL server at `postgres:5432` and creates the five databases listed above. [Local database initialization](infra/postgres/databases.sql)

For deployment, copy the examples to the private filenames in the table and set the real values there. The optional Compose override mounts those files read-only at runtime. It reads them from `.local/runtime-settings` by default. Set the Compose variable `SETTINGS_DIR` to use another directory on the host. [Compose override](compose.settings.yaml)

```sh
docker compose -f compose.yaml -f compose.settings.yaml up --build -d
```

The `.env` files serve Docker Compose and its infrastructure containers.

| Optional file | Reader | Purpose |
| --- | --- | --- |
| `.env` | Docker Compose | Selects the published ports, Compose files and settings directory |
| `infra/postgres/.env` | PostgreSQL container | Initializes the server account and supplies the five service passwords (`USERS_DB_PASSWORD` through `NOTIFICATIONS_DB_PASSWORD`) |
| `infra/rabbitmq/.env` | RabbitMQ container | Initializes the broker account with `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS` |

The PostgreSQL and RabbitMQ containers use their respective `.env.example` values by default. When you provision different credentials, give each client service a matching account in its private JSON. Rotate existing accounts on the server when reusing a persistent volume.

Users signs tokens with HS256. Queues, Visits, Reports and the Socket.IO adapter must have the same `Jwt.SigningKey` to verify them. Use a private key value of at least 32 bytes for a shared deployment. The initial manager password in `Users` must be 8 to 128 characters. Replace example credentials before publishing.

### Builds behind a TLS inspection proxy

Export the trusted public CA certificate in PEM format to `.local/ca.crt` and use the Compose override. The builds use this certificate to verify package downloads.

```powershell
docker compose -f compose.yaml -f compose.ca.yaml up --build -d
```

## Try the queue workflow

1. Sign in as a manager and open **Gestão**. Create a counter and a queue, or use the defaults.
2. In separate browser sessions, register two customers and take one ticket each from **Minhas senhas**.
3. In the manager session, open **Guichê**, select the queue and counter, then choose **Chamar próxima senha**.
4. The first customer sees the assigned counter. The second receives a notice and moves to the front of the queue.
5. Choose **Concluir atendimento**. Open **Relatórios** and select the queue to see its totals once the reporting service processes the event.

## Architecture

[Platform.sln](Platform.sln) contains the .NET projects under [Services](Services/). Each deployable component has its own Dockerfile.

| Component | Responsibility |
| --- | --- |
| [Users](Services/Users/) | Registers users, verifies password hashes with ASP.NET Core Identity, manages profiles and signs JWTs with role claims. |
| [Queues](Services/Queues/) | Issues tickets, tracks positions and reserves the next ticket over [gRPC](Services/Contracts/queues.proto). |
| [Visits](Services/Visits/) | Manages counters, calls, completions and history. Requests ticket reservations from Queues. |
| [Reports](Services/Reports/) | Consumes queue and visit events, stores reporting data and serves metrics over REST. |
| [Notifications](Services/Notifications/) | The C# worker consumes domain events and prepares private messages. Its Node.js transport runs the official Socket.IO server and delivers the messages to authenticated rooms. |
| [Frontend](frontend/) | An unprivileged Nginx container serves the browser application. The browser loads public service addresses from the static host and connects to each destination directly. |

```mermaid
flowchart LR
  Browser[Frontend in the browser]
  Static[Nginx] -->|HTML, JS and public configuration| Browser
  Browser -->|HTTP/REST| U[Users]
  Browser -->|HTTP/REST| Q[Queues]
  Browser -->|HTTP/REST| V[Visits]
  Browser -->|HTTP/REST| R[Reports]
  V -->|gRPC reservation| Q
  Q -->|AMQP ticket events| MQ[RabbitMQ]
  V -->|AMQP visit events| MQ
  MQ -->|AMQP| R
  subgraph Notifications
    N[C# notification worker]
    S[Socket.IO transport]
  end
  MQ -->|AMQP domain events| N
  N -->|AMQP prepared notices| MQ
  MQ -->|AMQP per-replica subscription| S
  S <-->|Socket.IO over WebSocket| Browser
  U -->|SQL| DU[(PostgreSQL users)]
  Q -->|SQL| DQ[(PostgreSQL queues)]
  V -->|SQL| DV[(PostgreSQL visits)]
  R -->|SQL| DR[(PostgreSQL reports)]
  N -->|SQL logs| DN[(PostgreSQL notifications)]
  S -->|SQL logs| DN
```

### Concurrency and recovery

- Issuing and reserving tickets lock the same queue row. Separate queues can progress independently. A partial unique index limits each customer to one waiting ticket per queue.
- Partial unique indexes limit each counter and agent to one pending or open visit. Completing a visit releases both in one transaction.
- Visits persists an operation ID before requesting a reservation. Queues records the result, including an empty queue. The recovery worker can retry the same ID after an interrupted call.
- Queues and Visits write events to their outboxes in the same transaction as the business change. Publishers archive the outbox rows after broker confirmation. Reports deduplicates deliveries by event ID.
- Connected customers receive private notices. A queue update or reconnection prompts the browser to fetch current positions and visits over REST.
- Each stateful service owns a database in PostgreSQL. Report and notification replicas share their respective durable queues. Each Socket.IO adapter has its own subscription to the notices exchange, so every replica can reach its local sockets. Local Compose runs one PostgreSQL instance and one RabbitMQ instance.

The local stack uses fixed HTTP ports. The notification worker can be replicated locally with `docker compose up -d --scale notifications=2`.

## Stored records and messaging

Every application table uses PostgreSQL `timestamptz` columns named `created_at`, `updated_at` and `deleted_at`. The database sets both initial timestamps, keeps `created_at` fixed and refreshes `updated_at` on each update. A row-level `DELETE` sets `deleted_at`. Active queries and work queues exclude archived rows. Operation IDs and event IDs remain reserved after archival so that retries cannot repeat a call or count an event twice.

RabbitMQ routes `ticket.issued`, `ticket.called`, `visit.started` and `visit.completed` through the `platform.events` topic exchange to the durable `notifications` and `reports` queues. The notification worker publishes private notices through the `platform.notices` fanout exchange. Each Socket.IO adapter binds an exclusive subscription to that exchange.

## Public addresses

| Destination | Compose default | Compose port setting | Frontend container variable |
| --- | --- | --- | --- |
| Frontend | http://localhost:8080 | PORT | — |
| Users | http://localhost:8081 | USERS_PORT | USERS_URL |
| Queues | http://localhost:8082 | QUEUES_PORT | QUEUES_URL |
| Visits | http://localhost:8083 | VISITS_PORT | VISITS_URL |
| Reports | http://localhost:8084 | REPORTS_PORT | REPORTS_URL |
| Notifications (Socket.IO) | http://localhost:8085 | SOCKETS_PORT | SOCKETS_URL |

Compose sets the frontend variables and the allowed browser origins from the published ports. On Railway, give each public service an HTTPS domain targeting container port 8080. Set the five frontend variables to their respective public origins (scheme and host, without a trailing slash). Set `FrontendOrigins` on each REST API and the Socket.IO adapter to the public frontend origin. Multiple origins are comma-separated. The Queues gRPC listener on container port 8081, PostgreSQL, and AMQP use the private network.

Open the [deployed frontend](https://vez-frontend-production.up.railway.app). Its [public configuration](https://vez-frontend-production.up.railway.app/config/endpoints.json) lists the current addresses.

## REST API

Requests and responses use JSON. Login returns `token` and `user`. Send `Authorization: Bearer <token>` on protected routes.

| Method and route | Purpose |
| --- | --- |
| `POST /api/users`, `POST /api/users/login` | Register a customer or sign in |
| `GET /api/users/me`, `PUT /api/users/me` | Read the current profile or change the name and renew the session |
| `POST /api/users/agents` | Register an agent as a manager |
| `GET /api/queues`, `POST /api/queues`, `PUT /api/queues/{id}` | List, create or rename queues |
| `DELETE /api/queues/{id}` | Archive an unused queue as a manager |
| `POST /api/queues/{id}/tickets`, `GET /api/queues/my-tickets` | Take a ticket or check ticket positions and counters |
| `GET /api/queues/{id}/waiting` | List up to 100 waiting customers in order |
| `GET /api/visits/counters`, `POST /api/visits/counters` | List counters and their occupancy or create a counter |
| `PUT /api/visits/counters/{id}`, `DELETE /api/visits/counters/{id}` | Rename or archive a counter as a manager |
| `POST /api/visits/calls` | Call the next ticket using `queueId`, `counterId` and a UUID in `operationId`. Reuse that UUID when retrying a call |
| `POST /api/visits/{id}/complete` | Complete the authenticated agent’s visit |
| `GET /api/visits` | Read recent visits. Customers see their own history |
| `GET /api/reports?queueId={id}` | Read staff metrics, optionally filtered by queue |

## Verification

Build with a .NET SDK that supports .NET 8.

```powershell
dotnet build Platform.sln -c Release
```

The integration test reads the published frontend configuration, checks browser preflights on all four REST origins and connects real Socket.IO clients directly to Notifications. It creates randomly suffixed accounts, a queue, counters and visits. Run it against a test or demo instance using Node.js 22.

```powershell
cd frontend
npm ci
npm run test:e2e
```

The test defaults to port 8080 and the example manager account. Set `BASE_URL`, `ADMIN_EMAIL` and `ADMIN_PASSWORD` to target another installation.

From the repository root, run the database lifecycle checks against the test stack. Each database rolls back its test records.

```powershell
Get-Content -Raw infra/postgres/tests/record-lifecycle.sql | docker compose exec -T postgres psql -X -U platform -d postgres
```

## Logs de aplicação

Users, Queues, Visits, Notifications, Reports e o adaptador Socket.IO escrevem um objeto JSON por linha no console. Cada processo grava seus eventos diretamente em lotes na tabela `public.application_logs` do banco do próprio serviço, usando o mesmo ID no console e no banco. Cada serviço registra as requisições que recebe. O Nginx registra o acesso aos arquivos estáticos.

| Nível | Uso |
| --- | --- |
| `info` | Inicialização, conexão com o broker e requisições concluídas com sucesso |
| `warn` | Respostas HTTP 4xx e falhas recuperáveis com nova tentativa |
| `error` | Respostas HTTP 5xx e falhas de processamento |
| `critical` | Falhas fatais que encerram o serviço |

O console usa stdout para `info` e `warn`, e stderr para `error` e `critical`. A rota HTTP registrada é o modelo da rota. O registro inclui método, status, duração em milissegundos e, quando disponível, o identificador de rastreamento. Os logs de aplicação omitem cabeçalhos, query strings, corpos de requisições e mensagens de exceções. Chamadas de saúde ficam fora do log de acesso.

### Configuração por serviço

Os dois processos de Notificações usam o banco `notifications`. A coluna `service` distingue o worker (`Notifications`) do transporte (`notification-sockets`). Cada serviço usa sua configuração `Postgres` para dados e logs. A gravação de logs usa uma conexão separada, fora das transações de negócio. Cada processo .NET aplica a retenção no seu banco, inclusive o worker de Notificações para os dois processos. O padrão de `Observability.RetentionDays` é 14. A limpeza roda na inicialização e a cada hora em lotes de mil.

O PostgreSQL do Compose provisiona um login `queue_desk_<serviço>` por banco e retira o privilégio de conexão de `PUBLIC` nos cinco bancos. O bootstrap administrativo cria as tabelas de logs antes da inicialização dos serviços. Em PostgreSQL gerenciado, execute `infra/postgres/databases.sql` como administrador para cada banco, com `psql -v db_name=... -v service_role=... -f infra/postgres/databases.sql` e a senha inicial na variável de ambiente `SERVICE_DB_PASSWORD`. Reexecutar preserva a senha de um papel já existente.

### Migração de uma instalação com logs centralizados

Em um volume Compose existente, execute na raiz do repositório:

```sh
docker compose up -d --build --wait postgres
docker compose exec -T postgres sh /docker-entrypoint-initdb.d/01-services.sh
docker compose up -d --build
python infra/postgres/migrate-service-logs.py --compose --user platform
```

Use o nome do administrador da instalação no último comando. Em instalações com JSON privado, atualize as credenciais `Postgres` dos serviços e configure os dois processos de Notificações com o mesmo banco antes de iniciar as novas versões. Para um servidor remoto, use as variáveis de conexão do cliente PostgreSQL, um `psql` no PATH e execute o script sem `--compose`. O parâmetro `--prefix vez_` seleciona os bancos do Railway. A migração pode ser repetida. Ela compara cada lote no destino antes de removê-lo da origem. Registros históricos do antigo gateway são movidos para `reports.public.retired_gateway_logs`, com a mesma retenção. Os bancos e volumes de negócio são preservados.

### Consulta

Use `docker compose logs -f users queues visits reports notifications notification-sockets` ou abra os logs do serviço na plataforma de deploy. Para localizar falhas, conecte-se ao banco do serviço e execute a consulta abaixo.

```sql
select occurred_at, service, level, message, exception_type, trace_id
from application_logs
where level in ('error', 'critical')
order by occurred_at desc
limit 50;
```

Para seguir uma requisição, filtre pelo `trace_id` e ordene por `occurred_at`. Em caso de indisponibilidade do PostgreSQL, o console continua recebendo eventos e cada processo mantém até 2.048 registros em memória para reenvio. O banco deduplica por ID. Reinícios abruptos ou uma interrupção que esgote o buffer podem causar perda da cópia no banco.
