# Vez · Distributed queue management

Customers take a ticket, track their place in line and receive a private notice when an agent calls them. Agents serve customers at counters. Managers can also create queues, register agents and review wait times and completed visits.

## Run locally

For a fresh installation, run these commands from the repository root with Docker Engine and Compose installed. For a deployment that already has data, follow the [database upgrade guide](infra/postgres/upgrade/README.md) first.

```powershell
Copy-Item .env.example .env
docker compose up --build -d
```

Open [Vez](http://localhost:8080). Registration creates a customer account. On first startup the services create the **General service** queue, **Counter 01** and the manager account configured by `ADMIN_EMAIL` and `ADMIN_PASSWORD`. The example credentials are `manager@queue.local` and `Manager-local-2026`. Set your own credentials and a JWT secret of at least 32 bytes before starting a shared installation.

The gateway listens on the loopback interface. Set `PORT` to use another port. Inspect the resource index at [/api](http://localhost:8080/api), follow calls with `docker compose logs -f api visits queues` and stop the services with `docker compose stop`. Named volumes persist PostgreSQL and RabbitMQ data across restarts.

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
| [API](API/) | Forwards REST requests to the services in [appsettings.json](API/appsettings.json) and routes frontend and Socket.IO traffic. |
| [Users](Services/Users/) | Registers users, verifies password hashes with ASP.NET Core Identity, manages profiles and signs JWTs with role claims. |
| [Queues](Services/Queues/) | Issues tickets, tracks positions and reserves the next ticket over [gRPC](Services/Contracts/queues.proto). |
| [Visits](Services/Visits/) | Manages counters, calls, completions and history. Requests ticket reservations from Queues. |
| [Notifications](Services/Notifications/) | Consumes domain events and publishes notices for the called customer and the next customer in line. |
| [Reports](Services/Reports/) | Projects events into a read database and reports ticket counts, average wait from issue to call, and completions by agent. |
| [Frontend](frontend/) | Serves the browser application and delivers notices through authenticated Socket.IO rooms. |

```mermaid
flowchart LR
  Browser <-->|HTTP and Socket.IO| API
  API <-->|HTTP and Socket.IO| Frontend
  API -->|REST| Users
  API -->|REST| Queues
  API -->|REST| Visits
  API -->|REST| Reports
  Visits -->|gRPC| Queues
  Queues -->|AMQP| RabbitMQ
  Visits -->|AMQP| RabbitMQ
  RabbitMQ -->|Domain events| Reports
  RabbitMQ -->|Domain events| Notifications
  Notifications -->|Notices| RabbitMQ
  RabbitMQ -->|Per-instance queue| Frontend
```

### Concurrency and recovery

- Issuing and reserving tickets lock the same queue row. Separate queues can progress independently. A partial unique index limits each customer to one waiting ticket per queue.
- Partial unique indexes limit each counter and agent to one pending or open visit. Completing a visit releases both in one transaction.
- Visits persists an operation ID before requesting a reservation. Queues records the result, including an empty queue. The recovery worker can retry the same ID after an interrupted call.
- Queues and Visits write events to their outboxes in the same transaction as the business change. Publishers remove events after broker confirmation. Reports deduplicates deliveries by event ID.
- Connected customers receive private notices. A queue update or reconnection prompts the browser to fetch current positions and visits over REST.
- Each stateful service owns a database in PostgreSQL. Report and notification replicas share their respective durable queues. Each frontend instance has its own subscription. Local Compose runs one PostgreSQL instance and one RabbitMQ instance.

To try application replicas, run `docker compose up -d --scale queues=2 --scale visits=2 --scale reports=2 --scale notifications=2`.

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
