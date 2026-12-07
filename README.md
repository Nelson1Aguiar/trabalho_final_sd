# Queue Desk · Gestão distribuída de filas

Clientes retiram senhas, acompanham sua posição na fila e recebem um aviso privado quando são chamados. Atendentes realizam atendimentos em guichês. Gestores também podem criar filas, cadastrar atendentes e consultar tempos de espera e atendimentos concluídos.

## Executar localmente

Em uma cópia limpa do repositório, com Docker e Compose 2.24 ou posterior:

```sh
docker compose up --build -d
```

Abra o [Queue Desk](http://localhost:8080) e use **Criar conta** para cadastrar um cliente. O gestor de exemplo é `manager@queue.local`, com senha `Manager-local-2026`. Uma instalação nova cria a fila **Atendimento geral** e o **Guichê 01**. O Compose publica o frontend na interface local. O navegador envia requisições diretamente à origem de cada serviço. Volumes nomeados preservam os dados do PostgreSQL e do RabbitMQ.

Os esquemas dos serviços inicializam bancos vazios. Para experimentar esta versão junto a uma instalação anterior, escolha um projeto Compose separado e uma porta livre. Volumes existentes do PostgreSQL exigem a versão do esquema com a qual foram criados.

### Configuração por serviço

Cada projeto .NET executável inclui um `appsettings.json` versionado com **exemplos locais** funcionais. Uma cópia nova do repositório funciona com esses arquivos.

Quatro serviços expõem endpoints REST e possuem bancos de dados de negócio. Cada serviço grava logs em seu próprio banco PostgreSQL. O worker de notificações e seu transporte Socket.IO compartilham o banco de notificações.

| Componente e exemplo | Banco PostgreSQL | Outras configurações | Nome do JSON privado |
| --- | --- | --- | --- |
| [Users](Services/Users/appsettings.json) | `users` | Chave de assinatura JWT e conta inicial do gestor | `users.json` |
| [Queues](Services/Queues/appsettings.json) | `queues` | RabbitMQ, verificação JWT e portas REST/gRPC | `queues.json` |
| [Visits](Services/Visits/appsettings.json) | `visits` | RabbitMQ, verificação JWT e endereço gRPC de Queues | `visits.json` |
| [Reports](Services/Reports/appsettings.json) | `reports` | RabbitMQ e verificação JWT | `reports.json` |
| [Worker de notificações](Services/Notifications/appsettings.json) | `notifications` | RabbitMQ | `notifications.json` |
| [Adaptador Socket.IO de notificações](Services/Notifications/SocketIO/settings.json) | `notifications` | RabbitMQ e verificação JWT | `notification-sockets.json` |
| Frontend | — | Origens públicas dos serviços em `/config/endpoints.json`, gerado na inicialização do contêiner | — |

Para conectar um serviço ao PostgreSQL, preencha `Host`, `Port`, `Database`, `Username` e `Password` em `Postgres` no JSON privado do serviço. O exemplo local do Compose usa um servidor PostgreSQL em `postgres:5432` e cria os cinco bancos listados acima. [Inicialização dos bancos locais](infra/postgres/databases.sql)

Para implantação, copie os exemplos para os nomes de arquivos privados da tabela e configure os valores reais. O arquivo complementar opcional do Compose monta esses arquivos somente para leitura durante a execução. Por padrão, ele os lê de `.local/runtime-settings`. Configure a variável `SETTINGS_DIR` do Compose para usar outro diretório no host. [Configuração complementar do Compose](compose.settings.yaml)

```sh
docker compose -f compose.yaml -f compose.settings.yaml up --build -d
```

Os arquivos `.env` são usados pelo Docker Compose e seus contêineres de infraestrutura.

| Arquivo opcional | Usado por | Finalidade |
| --- | --- | --- |
| `.env` | Docker Compose | Define as portas publicadas, arquivos Compose e diretório de configurações |
| `infra/postgres/.env` | Contêiner PostgreSQL | Inicializa a conta do servidor e fornece as cinco senhas dos serviços (`USERS_DB_PASSWORD` até `NOTIFICATIONS_DB_PASSWORD`) |
| `infra/rabbitmq/.env` | Contêiner RabbitMQ | Inicializa a conta do broker com `RABBITMQ_DEFAULT_USER` e `RABBITMQ_DEFAULT_PASS` |

Os contêineres PostgreSQL e RabbitMQ usam, por padrão, os valores dos respectivos arquivos `.env.example`. Ao configurar outras credenciais, informe uma conta correspondente no JSON privado de cada serviço cliente. Ao reutilizar um volume persistente, atualize as credenciais das contas existentes no servidor.

Users assina tokens com HS256. Queues, Visits, Reports e o adaptador Socket.IO devem ter a mesma `Jwt.SigningKey` para verificá-los. Use uma chave privada de pelo menos 32 bytes em uma implantação compartilhada. A senha inicial do gestor em `Users` deve ter de 8 a 128 caracteres. Substitua as credenciais de exemplo antes da publicação.

### Builds atrás de um proxy de inspeção TLS

Exporte o certificado público da autoridade certificadora confiável em formato PEM para `.local/ca.crt` e use a configuração complementar do Compose. Os builds usam esse certificado para verificar os downloads de pacotes.

```powershell
docker compose -f compose.yaml -f compose.ca.yaml up --build -d
```

## Experimentar o fluxo de atendimento

1. Entre como gestor e abra **Gestão**. Crie um guichê e uma fila ou use os padrões.
2. Em sessões separadas do navegador, cadastre dois clientes e retire uma senha para cada um em **Minhas senhas**.
3. Na sessão do gestor, abra **Guichê**, selecione a fila e o guichê e escolha **Chamar próxima senha**.
4. O primeiro cliente vê o guichê designado. O segundo recebe um aviso e passa para o início da fila.
5. Escolha **Concluir atendimento**. Abra **Relatórios** e selecione a fila para ver seus totais após o serviço de relatórios processar o evento.

## Arquitetura

[Platform.sln](Platform.sln) contém os projetos .NET em [Services](Services/). Cada componente implantável possui seu próprio Dockerfile.

| Componente | Responsabilidade |
| --- | --- |
| [Users](Services/Users/) | Cadastra usuários, verifica hashes de senhas com ASP.NET Core Identity, gerencia perfis e assina JWTs com permissões por função. |
| [Queues](Services/Queues/) | Emite senhas, acompanha posições e reserva a próxima senha por [gRPC](Services/Contracts/queues.proto). |
| [Visits](Services/Visits/) | Gerencia guichês, chamadas, conclusões e histórico. Solicita reservas de senhas a Queues. |
| [Reports](Services/Reports/) | Consome eventos de filas e atendimentos, armazena dados para relatórios e disponibiliza métricas por REST. |
| [Notifications](Services/Notifications/) | O worker em C# consome eventos de domínio e prepara mensagens privadas. O transporte em Node.js executa o servidor oficial Socket.IO e entrega as mensagens a salas autenticadas. |
| [Frontend](frontend/) | Um contêiner Nginx sem privilégios serve a aplicação. O navegador carrega os endereços públicos dos serviços e se conecta diretamente a cada destino. |

```mermaid
flowchart LR
  Browser[Frontend no navegador]
  Static[Nginx] -->|HTML, JS e configuração pública| Browser
  Browser -->|HTTP/REST| U[Users]
  Browser -->|HTTP/REST| Q[Queues]
  Browser -->|HTTP/REST| V[Visits]
  Browser -->|HTTP/REST| R[Reports]
  V -->|Reserva gRPC| Q
  Q -->|Eventos de senha AMQP| MQ[RabbitMQ]
  V -->|Eventos de atendimento AMQP| MQ
  MQ -->|AMQP| R
  subgraph Notifications
    N[Worker de notificações em C#]
    S[Transporte Socket.IO]
  end
  MQ -->|Eventos de domínio AMQP| N
  N -->|Avisos preparados AMQP| MQ
  MQ -->|Assinatura AMQP por réplica| S
  S <-->|Socket.IO sobre WebSocket| Browser
  U -->|SQL| DU[(PostgreSQL users)]
  Q -->|SQL| DQ[(PostgreSQL queues)]
  V -->|SQL| DV[(PostgreSQL visits)]
  R -->|SQL| DR[(PostgreSQL reports)]
  N -->|Logs SQL| DN[(PostgreSQL notifications)]
  S -->|Logs SQL| DN
```

### Concorrência e recuperação

- A emissão e a reserva de senhas bloqueiam a mesma linha da fila. Filas diferentes avançam independentemente. Um índice único parcial limita cada cliente a uma senha em espera por fila.
- Índices únicos parciais limitam cada guichê e atendente a um atendimento pendente ou aberto. A conclusão libera ambos em uma transação.
- Visits persiste um identificador de operação antes de solicitar uma reserva. Queues registra o resultado, inclusive quando a fila está vazia. O worker de recuperação pode tentar novamente com o mesmo identificador após uma chamada interrompida.
- Queues e Visits gravam eventos em suas outboxes na mesma transação da alteração de negócio. Os publicadores arquivam os registros da outbox após a confirmação do broker. Reports elimina entregas duplicadas pelo identificador do evento.
- Clientes conectados recebem avisos privados. Uma atualização da fila ou reconexão leva o navegador a consultar posições e atendimentos atuais por REST.
- Cada serviço com estado possui um banco PostgreSQL. As réplicas de relatórios e notificações compartilham suas respectivas filas duráveis. Cada adaptador Socket.IO possui uma assinatura própria da exchange de avisos, permitindo que cada réplica alcance suas conexões locais. O Compose local executa uma instância PostgreSQL e uma RabbitMQ.

O ambiente local usa portas HTTP fixas. O worker de notificações pode ser replicado localmente com `docker compose up -d --scale notifications=2`.

## Registros armazenados e mensageria

Todas as tabelas da aplicação usam colunas PostgreSQL `timestamptz` chamadas `created_at`, `updated_at` e `deleted_at`. O banco define os dois horários iniciais, mantém `created_at` fixo e atualiza `updated_at` a cada alteração. Um `DELETE` de linha preenche `deleted_at`. Consultas ativas e filas de trabalho excluem registros arquivados. Identificadores de operações e eventos permanecem reservados após o arquivamento para impedir chamadas repetidas ou contagem duplicada de eventos.

O RabbitMQ encaminha `ticket.issued`, `ticket.called`, `visit.started` e `visit.completed` pela exchange de tópico `platform.events` para as filas duráveis `notifications` e `reports`. O worker de notificações publica avisos privados pela exchange fanout `platform.notices`. Cada adaptador Socket.IO associa uma assinatura exclusiva a essa exchange.

## Endereços públicos

| Destino | Padrão do Compose | Configuração de porta do Compose | Variável do contêiner frontend |
| --- | --- | --- | --- |
| Frontend | http://localhost:8080 | PORT | — |
| Users | http://localhost:8081 | USERS_PORT | USERS_URL |
| Queues | http://localhost:8082 | QUEUES_PORT | QUEUES_URL |
| Visits | http://localhost:8083 | VISITS_PORT | VISITS_URL |
| Reports | http://localhost:8084 | REPORTS_PORT | REPORTS_URL |
| Notifications (Socket.IO) | http://localhost:8085 | SOCKETS_PORT | SOCKETS_URL |

O Compose define as variáveis do frontend e as origens permitidas do navegador a partir das portas publicadas. No Railway, atribua a cada serviço público um domínio HTTPS direcionado à porta 8080 do contêiner. Configure as cinco variáveis do frontend com suas respectivas origens públicas, incluindo protocolo e host, sem barra final. Configure `FrontendOrigins` em cada API REST e no adaptador Socket.IO com a origem pública do frontend. Separe múltiplas origens por vírgulas. O listener gRPC de Queues na porta 8081 do contêiner, o PostgreSQL e o AMQP usam a rede privada.

Abra o [frontend publicado](https://vez-frontend-production.up.railway.app). Sua [configuração pública](https://vez-frontend-production.up.railway.app/config/endpoints.json) lista os endereços atuais.

## REST API

Requisições e respostas usam JSON. O login retorna `token` e `user`. Envie `Authorization: Bearer <token>` nas rotas protegidas.

| Método e rota | Finalidade |
| --- | --- |
| `POST /api/users`, `POST /api/users/login` | Cadastrar cliente ou entrar |
| `GET /api/users/me`, `PUT /api/users/me` | Consultar o perfil atual ou alterar o nome e renovar a sessão |
| `POST /api/users/agents` | Cadastrar atendente como gestor |
| `GET /api/queues`, `POST /api/queues`, `PUT /api/queues/{id}` | Listar, criar ou renomear filas |
| `DELETE /api/queues/{id}` | Arquivar uma fila sem uso como gestor |
| `POST /api/queues/{id}/tickets`, `GET /api/queues/my-tickets` | Retirar senha ou consultar posições e guichês |
| `GET /api/queues/{id}/waiting` | Listar até 100 clientes em espera na ordem da fila |
| `GET /api/visits/counters`, `POST /api/visits/counters` | Listar guichês e sua ocupação ou criar um guichê |
| `PUT /api/visits/counters/{id}`, `DELETE /api/visits/counters/{id}` | Renomear ou arquivar um guichê como gestor |
| `POST /api/visits/calls` | Chamar a próxima senha usando `queueId`, `counterId` e um UUID em `operationId`. Reutilize o UUID ao tentar novamente |
| `POST /api/visits/{id}/complete` | Concluir o atendimento do atendente autenticado |
| `GET /api/visits` | Consultar atendimentos recentes. Clientes veem o próprio histórico |
| `GET /api/reports?queueId={id}` | Consultar métricas da equipe, com filtro opcional por fila |

## Verificação

Compile com um .NET SDK compatível com .NET 8.

```powershell
dotnet build Platform.sln -c Release
```

O teste de integração lê a configuração publicada do frontend, verifica as requisições preflight do navegador nas quatro origens REST e conecta clientes Socket.IO reais diretamente a Notifications. Ele cria contas com sufixos aleatórios, uma fila, guichês e atendimentos. Execute-o em uma instância de teste ou demonstração usando Node.js 22.

```powershell
cd frontend
npm ci
npm run test:e2e
```

O teste usa por padrão a porta 8080 e a conta de gestor de exemplo. Configure `BASE_URL`, `ADMIN_EMAIL` e `ADMIN_PASSWORD` para apontar para outra instalação.

Na raiz do repositório, execute as verificações do ciclo de vida dos registros no ambiente de teste. Cada banco reverte seus registros de teste.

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
