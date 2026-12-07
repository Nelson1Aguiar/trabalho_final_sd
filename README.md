# Queue Desk · Distributed queue management

Customers take a ticket, track their place in line and receive a private notice when an agent calls them. Agents serve customers at counters. Managers can also create queues, register agents and review wait times and completed visits.

## Run locally

From a clean checkout with Docker and Compose 2.24 or newer:

```sh
docker compose up --build -d
```

Open [Queue Desk](http://localhost:8080) and use **Criar conta** for a customer account. The example manager is `manager@queue.local` with password `Manager-local-2026`. A fresh installation creates the **Atendimento geral** queue and **Guichê 01**. The gateway publishes a loopback port. Set `PORT` for Compose to change it. The [resource index](http://localhost:8080/api) lists the public REST groups. Named volumes preserve PostgreSQL and RabbitMQ data.

The service schemas initialize empty databases. To try this baseline alongside an older deployment, choose a separate Compose project and a free port. Existing PostgreSQL volumes require the schema version they were created with.

### Configuration by service

Each executable .NET project includes a tracked `appsettings.json` with working **local examples**. A fresh checkout runs with these files.

The `API/` project is the public gateway. For example, it forwards `GET /api/queues` over HTTP to Queues, which runs the SQL query. The gateway's configuration contains the upstream URLs. Database connections belong to the four services that execute SQL. [Gateway routes](API/Program.cs) · [PostgreSQL connection setup](Services/Infrastructure/Platform.cs)

| Component and example | PostgreSQL database | Other settings | Private JSON filename |
| --- | --- | --- | --- |
| [API gateway](API/appsettings.json) | — | REST destinations, frontend and Socket.IO destination | `api.json` |
| [Users](Services/Users/appsettings.json) | `users` | JWT signing key and initial manager account | `users.json` |
| [Queues](Services/Queues/appsettings.json) | `queues` | RabbitMQ, JWT verification and REST/gRPC listen ports | `queues.json` |
| [Visits](Services/Visits/appsettings.json) | `visits` | RabbitMQ, JWT verification and the Queues gRPC address | `visits.json` |
| [Reports](Services/Reports/appsettings.json) | `reports` | RabbitMQ and JWT verification | `reports.json` |
| [Notifications worker](Services/Notifications/appsettings.json) | — | RabbitMQ | `notifications.json` |
| [Notifications Socket.IO adapter](Services/Notifications/SocketIO/settings.json) | — | RabbitMQ and the Users URL for session validation | `notification-sockets.json` |
| Frontend | — | Uses same-origin `/api` and `/socket.io` paths | — |

To point a service at your PostgreSQL server, fill in `Host`, `Port`, `Database`, `Username` and `Password` under `Postgres` in that service's private JSON. The local Compose example uses one PostgreSQL server at `postgres:5432` and creates the four databases listed above. [Local database initialization](infra/postgres/databases.sql)

For deployment, copy the examples to the private filenames in the table and set the real values there. The optional Compose override mounts those files read-only at runtime. It reads them from `.local/runtime-settings` by default. Set the Compose variable `SETTINGS_DIR` to use another directory on the host. [Compose override](compose.settings.yaml)

```sh
docker compose -f compose.yaml -f compose.settings.yaml up --build -d
```

The `.env` files serve Docker Compose and its infrastructure containers.

| Optional file | Reader | Purpose |
| --- | --- | --- |
| `.env` | Docker Compose | Sets the published gateway port with `PORT` and can select Compose files or the settings directory |
| `infra/postgres/.env` | PostgreSQL container | Initializes the server account with `POSTGRES_USER` and `POSTGRES_PASSWORD` |
| `infra/rabbitmq/.env` | RabbitMQ container | Initializes the broker account with `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS` |

The PostgreSQL and RabbitMQ containers use their respective `.env.example` values by default. When you provision different credentials, give each client service a matching account in its private JSON. Rotate existing accounts on the server when reusing a persistent volume.

Users signs tokens with HS256. Queues, Visits and Reports must have the same `Jwt.SigningKey` to verify them. Use a private key value of at least 32 bytes for a shared deployment. The initial manager password in `Users` must be 8 to 128 characters. Replace example credentials before publishing.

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

[Platform.sln](Platform.sln) contains the gateway and the .NET projects under [Services](Services/). Each deployable component has its own Dockerfile.

| Component | Responsibility |
| --- | --- |
| [API](API/) | Forwards REST requests to the services in [appsettings.json](API/appsettings.json) and routes static pages and Socket.IO connections to their respective backends. |
| [Users](Services/Users/) | Registers users, verifies password hashes with ASP.NET Core Identity, manages profiles and signs JWTs with role claims. |
| [Queues](Services/Queues/) | Issues tickets, tracks positions and reserves the next ticket over [gRPC](Services/Contracts/queues.proto). |
| [Visits](Services/Visits/) | Manages counters, calls, completions and history. Requests ticket reservations from Queues. |
| [Reports](Services/Reports/) | Consumes queue and visit events, stores reporting data and serves metrics over REST. |
| [Notifications](Services/Notifications/) | The C# worker consumes domain events and prepares private messages. Its Node.js transport runs the official Socket.IO server and delivers the messages to authenticated rooms. |
| [Frontend](frontend/) | An unprivileged Nginx container serves the browser application. The static host shares a Compose network only with the gateway. |

```mermaid
flowchart LR
  Browser -->|HTTP| API[Gateway]
  API -->|Static files| Front[Frontend]
  API -->|REST| U[Users]
  API -->|REST| Q[Queues]
  API -->|REST| V[Visits]
  API -->|REST| R[Reports]
  V -->|gRPC| Q
  Q -->|AMQP events| MQ[RabbitMQ]
  V -->|AMQP events| MQ
  MQ -->|Domain events| R
  subgraph Notifications
    N[.NET worker]
    S[Socket.IO adapter]
  end
  MQ -->|Domain events| N
  N -->|Prepared notices| MQ
  MQ -->|Per-adapter subscription| S
  S -->|Validate session| U
  S <-->|Socket.IO| API
  API <-->|Socket.IO| Browser
```

### Concurrency and recovery

- Issuing and reserving tickets lock the same queue row. Separate queues can progress independently. A partial unique index limits each customer to one waiting ticket per queue.
- Partial unique indexes limit each counter and agent to one pending or open visit. Completing a visit releases both in one transaction.
- Visits persists an operation ID before requesting a reservation. Queues records the result, including an empty queue. The recovery worker can retry the same ID after an interrupted call.
- Queues and Visits write events to their outboxes in the same transaction as the business change. Publishers archive the outbox rows after broker confirmation. Reports deduplicates deliveries by event ID.
- Connected customers receive private notices. A queue update or reconnection prompts the browser to fetch current positions and visits over REST.
- Each stateful service owns a database in PostgreSQL. Report and notification replicas share their respective durable queues. Each Socket.IO adapter has its own subscription to the notices exchange, so every replica can reach its local sockets. Local Compose runs one PostgreSQL instance and one RabbitMQ instance.

To try application replicas, run `docker compose up -d --scale queues=2 --scale visits=2 --scale reports=2 --scale notifications=2 --scale notification-sockets=2`.

## Stored records and messaging

Every application table uses PostgreSQL `timestamptz` columns named `created_at`, `updated_at` and `deleted_at`. The database sets both initial timestamps, keeps `created_at` fixed and refreshes `updated_at` on each update. A row-level `DELETE` sets `deleted_at`. Active queries and work queues exclude archived rows. Operation IDs and event IDs remain reserved after archival so that retries cannot repeat a call or count an event twice.

RabbitMQ routes `ticket.issued`, `ticket.called`, `visit.started` and `visit.completed` through the `platform.events` topic exchange to the durable `notifications` and `reports` queues. The notification worker publishes private notices through the `platform.notices` fanout exchange. Each Socket.IO adapter binds an exclusive subscription to that exchange.

## REST API

Requests and responses use JSON. Login returns `token` and `user`. Send `Authorization: Bearer <token>` on protected routes.

| Method and route | Purpose |
| --- | --- |
| `POST /api/users`, `POST /api/users/login` | Register a customer or sign in |
| `GET /api/users/me`, `PUT /api/users/me` | Read the current profile or change the name and renew the session |
| `POST /api/users/agents` | Register an agent as a manager |
| `GET /api/queues`, `POST /api/queues`, `PUT /api/queues/{id}` | List, create or rename queues |
| `POST /api/queues/{id}/tickets`, `GET /api/queues/my-tickets` | Take a ticket or check ticket positions and counters |
| `GET /api/queues/{id}/waiting` | List up to 100 waiting customers in order |
| `GET /api/visits/counters`, `POST /api/visits/counters` | List counters and their occupancy or create a counter |
| `POST /api/visits/calls` | Call the next ticket using `queueId`, `counterId` and a UUID in `operationId`. Reuse that UUID when retrying a call |
| `POST /api/visits/{id}/complete` | Complete the authenticated agent’s visit |
| `GET /api/visits` | Read recent visits. Customers see their own history |
| `GET /api/reports?queueId={id}` | Read staff metrics, optionally filtered by queue |

## Verification

Build with a .NET SDK that supports .NET 8.

```powershell
dotnet build Platform.sln -c Release
```

The integration test runs through the gateway with real Socket.IO clients. It creates randomly suffixed accounts, a queue, counters and visits. Run it against a test or demo instance using Node.js 22.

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

A API, Users, Queues, Visits, Notifications, Reports e o adaptador Socket.IO escrevem um objeto JSON por linha no console. O mesmo evento, com o mesmo `id`, segue em segundo plano para `POST /internal/logs` no Reports. O Reports grava os lotes em `application_logs` no seu próprio PostgreSQL. O navegador continua usando a API e o Socket.IO. As requisições públicas aos arquivos do frontend aparecem nos logs HTTP da API.

| Nível | Uso |
| --- | --- |
| `info` | Inicialização, conexão com o broker e requisições concluídas com sucesso |
| `warn` | Respostas HTTP 4xx e falhas recuperáveis com nova tentativa |
| `error` | Respostas HTTP 5xx e falhas de processamento |
| `critical` | Falhas fatais que encerram o serviço |

O console usa stdout para `info` e `warn`, e stderr para `error` e `critical`. A rota HTTP registrada é o modelo da rota. O registro inclui método, status, duração em milissegundos e, quando disponível, o identificador de rastreamento. Os logs de aplicação omitem cabeçalhos, query strings, corpos de requisições e mensagens de exceções. Chamadas de saúde e de ingestão ficam fora do log de acesso.

### Configuração por serviço

Configure `Observability.Endpoint` e `Observability.Key` no appsettings privado de cada aplicação .NET e na seção equivalente do `settings.json` privado do Socket.IO. No Compose, o endpoint é `http://reports:8080/internal/logs`. No deploy individual, use o DNS privado e a porta do Reports. Gere uma chave aleatória exclusiva do ambiente e use o mesmo valor nos sete processos. A chave versionada serve apenas para desenvolvimento local. O frontend não recebe essa chave. Mantenha o Reports na rede privada e exponha pela API apenas a rota pública de relatórios.

Somente o Reports usa `Observability.RetentionDays`. O padrão é 14 dias. A limpeza roda na inicialização e a cada hora, em lotes de mil registros.

### Consulta

Use `docker compose logs -f api queues reports` ou abra os logs do serviço na plataforma de deploy. Para localizar falhas no banco do Reports:

```sql
select occurred_at, service, level, message, exception_type, trace_id
from application_logs
where level in ('error', 'critical')
order by occurred_at desc
limit 50;
```

Para seguir uma requisição entre a API e o serviço, filtre pelo mesmo `trace_id` e ordene por `occurred_at`. Em caso de indisponibilidade do coletor, o console continua recebendo eventos e cada processo mantém até 2.048 registros em memória para reenvio. O banco deduplica por ID. Reinícios abruptos ou uma interrupção que esgote o buffer podem causar perda da cópia no banco.
