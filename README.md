# Vez · Distributed queue management

Customers take a ticket, track their place in line and receive a private notice when an agent calls them. Agents serve customers at counters. Managers can also create queues, register agents and review wait times and completed visits.

## Run locally

From a clean checkout with Docker and Compose 2.24 or newer:

```sh
docker compose up --build -d
```

Open [Vez](http://localhost:8080) and use **Create account** for a customer account. The example manager is `manager@queue.local` with password `Manager-local-2026`. A fresh installation creates the **General service** queue and **Counter 01**. The gateway publishes a loopback port. Set `PORT` for Compose to change it. The [resource index](http://localhost:8080/api) lists the public REST groups. Named volumes preserve PostgreSQL and RabbitMQ data.

When upgrading an installation that uses the original Portuguese schemas, follow the [database upgrade guide](infra/postgres/upgrade/README.md) before starting the application services.

### Configuration by service

Each executable .NET project includes a tracked `appsettings.json` with working **local examples**. A fresh checkout runs with these files. The frontend serves static files and uses same-origin paths in the browser.

| Component | Settings it uses |
| --- | --- |
| [API](API/appsettings.json) | Four REST destinations, the static frontend and the Socket.IO destination |
| [Users](Services/Users/appsettings.json) | Its PostgreSQL database, JWT signing key and initial manager account |
| [Queues](Services/Queues/appsettings.json) | Its PostgreSQL database, RabbitMQ, JWT verification and REST/gRPC listen ports |
| [Visits](Services/Visits/appsettings.json) | Its PostgreSQL database, RabbitMQ, JWT verification and the Queues gRPC address |
| [Reports](Services/Reports/appsettings.json) | Its PostgreSQL database, RabbitMQ and JWT verification |
| [Notifications worker](Services/Notifications/appsettings.json) | RabbitMQ |
| [Notifications Socket.IO adapter](Services/Notifications/SocketIO/settings.json) | RabbitMQ for notices and the Users URL to authenticate a socket |
| Frontend | Static HTML, CSS, JavaScript and the browser Socket.IO client. Business requests use `/api`; incoming notices use `/socket.io` |
| PostgreSQL and RabbitMQ | The official images read their own bootstrap settings from `infra/postgres/` and `infra/rabbitmq/` |

**Private deployment settings.** Keep the tracked examples in place. Store full JSON copies with real values on the deployment host. The optional [Compose override](compose.settings.yaml) mounts each private file read-only into its service at runtime. This also keeps the private values out of the images. Set `SETTINGS_DIR` to the directory containing `api.json`, `users.json`, `queues.json`, `visits.json`, `reports.json`, `notifications.json` and `notification-sockets.json`, following the matching examples above. The default directory for this override is `.local/runtime-settings`.

```sh
docker compose -f compose.yaml -f compose.settings.yaml up --build -d
```

The root `.env` is optional and configures Compose, for example the published port. PostgreSQL and RabbitMQ load their infrastructure examples and accept an optional `.env` alongside each one. Their client credentials must match accounts provisioned on the corresponding server. Changing a bootstrap password in a file does not rotate an existing account in a persistent volume.

Users signs tokens with HS256. Queues, Visits and Reports must have the same `Jwt.SigningKey` to verify them. Use a private key value of at least 32 bytes for a shared deployment. The initial manager password in `Users` must be 8 to 128 characters. Replace example credentials before publishing.

### Builds behind a TLS inspection proxy

Export the trusted public CA certificate in PEM format to `.local/ca.crt` and use the Compose override. The builds use this certificate to verify package downloads.

```powershell
docker compose -f compose.yaml -f compose.ca.yaml up --build -d
```

## Try the queue workflow

1. Sign in as a manager and open **Management**. Create a counter and a queue, or use the defaults.
2. In separate browser sessions, register two customers and take one ticket each from **My tickets**.
3. In the manager session, open **Counter**, select the queue and counter, then choose **Call next ticket**.
4. The first customer sees the assigned counter. The second receives a notice and moves to the front of the queue.
5. Choose **Complete visit**. Open **Reports** and select the queue to see its totals once the reporting service processes the event.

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
- Queues and Visits write events to their outboxes in the same transaction as the business change. Publishers remove events after broker confirmation. Reports deduplicates deliveries by event ID.
- Connected customers receive private notices. A queue update or reconnection prompts the browser to fetch current positions and visits over REST.
- Each stateful service owns a database in PostgreSQL. Report and notification replicas share their respective durable queues. Each Socket.IO adapter has its own subscription to the notices exchange, so every replica can reach its local sockets. Local Compose runs one PostgreSQL instance and one RabbitMQ instance.

To try application replicas, run `docker compose up -d --scale queues=2 --scale visits=2 --scale reports=2 --scale notifications=2 --scale notification-sockets=2`.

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
