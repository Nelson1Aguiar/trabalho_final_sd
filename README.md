# Vez · Plataforma de atendimento com filas distribuídas

O cliente retira uma senha, acompanha sua posição e recebe o aviso de chamada. Na mesma aplicação, atendentes operam os guichês e gestores consultam a espera média e a quantidade de atendimentos concluídos por pessoa.

## Executar

Com Docker Desktop ou Docker Engine e o plugin Compose, execute na raiz do repositório. O primeiro build baixa as imagens e as dependências.

```powershell
Copy-Item .env.example .env
docker compose up --build -d
```

Abra [a plataforma local](http://localhost:8080). O cadastro na tela de entrada cria uma conta de cliente. A primeira inicialização também cria a fila **Atendimento geral**, o **Guichê 01** e a conta de gestão definida por `ADMIN_EMAIL` e `ADMIN_PASSWORD`. O exemplo local usa `gestao@fila.local` e `Gestao-local-2026`. Defina suas próprias credenciais e uma chave JWT de pelo menos 32 bytes antes da primeira inicialização de um ambiente compartilhado.

O Compose publica a porta do gateway em loopback. A página inicial abre o frontend, e o índice de recursos REST fica em [localhost:8080/api](http://localhost:8080/api). A variável `PORT` permite escolher outra porta. Use `docker compose logs -f api atendimentos filas` para acompanhar as chamadas e `docker compose stop` para interromper os serviços. Os volumes nomeados preservam os bancos e as mensagens.

### Build em redes com inspeção TLS

Se o antivírus ou proxy assina o tráfego HTTPS, exporte a **CA pública** confiável do computador em formato PEM para `.local/ca.crt`. O arquivo adicional do Compose disponibiliza esse certificado durante o download dos pacotes. A validação TLS continua ativa.

```powershell
docker compose -f compose.yaml -f compose.ca.yaml up --build -d
```

## Demonstrar uma chamada

1. Entre como gestor e abra **Gestão**. Nessa tela é possível cadastrar um atendente, criar um guichê e criar ou renomear filas. O gestor também pode operar um guichê.
2. Em outra janela de navegador, crie uma conta de cliente e retire uma senha em **Minhas senhas**. Um segundo cliente na mesma fila permite observar a mudança de posição.
3. Na janela da equipe, abra **Guichê**, escolha a fila e o guichê e clique em **Chamar próxima senha**.
4. O cliente chamado vê a indicação do guichê. O próximo recebe um aviso e passa à primeira posição.
5. Clique em **Concluir atendimento**. O registro aparece no histórico e, após o consumo dos eventos, no relatório. Em **Relatórios**, selecione uma fila para limitar os indicadores.

## Arquitetura

A pasta [API](API/) contém o gateway público em ASP.NET Core. Suas rotas são registradas em [Program.cs](API/Program.cs), e os endereços internos ficam em [appsettings.json](API/appsettings.json). A pasta [MS](MS/) reúne os cinco microsserviços. Para alterar uma regra de emissão de senha, por exemplo, abra [MS/Filas](MS/Filas/).

| Componente | Responsabilidade e comunicação |
| --- | --- |
| API | Gateway HTTP que encaminha cada rota REST ao serviço responsável e as conexões Socket.IO ao frontend. |
| Usuários | API REST em C# para cadastro, login, perfil e criação de atendentes. Usa ASP.NET Core Identity para o hash das senhas e emite JWT com o papel do usuário. |
| Filas | API REST para filas, emissão e acompanhamento de senhas. O servidor gRPC reserva a próxima senha em ordem de chegada e registra eventos para publicação via AMQP. |
| Atendimentos | API REST para guichês, chamadas, conclusão e histórico. Usa gRPC para obter a senha e publica os eventos de atendimento no RabbitMQ. |
| Notificações | Consumidor .NET que transforma eventos em avisos de proximidade e chamada. Publica os destinatários e a atualização da fila no exchange de avisos. |
| Relatórios | Consumidor .NET que mantém um banco de leitura próprio. A API REST oferece totais acumulados, espera média entre emissão e chamada e conclusões por atendente. |
| Frontend | HTML, CSS e JavaScript. O servidor Node.js entrega os arquivos e distribui os avisos às salas autenticadas do Socket.IO. |

```mermaid
flowchart LR
  Web[Navegador] <-->|HTTP e Socket.IO| API[API pública]
  API <-->|Interface e Socket.IO| Front[Frontend]
  API -->|REST| U[Usuários]
  API -->|REST| F[Filas]
  API -->|REST| A[Atendimentos]
  API -->|REST| R[Relatórios]
  A -->|gRPC| F
  F -->|AMQP| MQ[RabbitMQ]
  A -->|AMQP| MQ
  MQ -->|Eventos de domínio| R
  MQ -->|Eventos de domínio| N[Notificações]
  N -->|Exchange de avisos| MQ
  MQ -->|Fila exclusiva por instância| Front
```

O PostgreSQL hospeda um banco por serviço que persiste dados. A solução `Plataforma.sln` inclui a API e os projetos em `MS/`. O contrato de chamada está em `MS/Contratos/filas.proto`. Cada componente tem seu Dockerfile. Os serviços de infraestrutura estão em `infra/`.

### Concorrência e recuperação

- **Ordem de chegada.** A emissão e a reserva adquirem o bloqueio da mesma fila no PostgreSQL. Filas diferentes operam em paralelo. Uma restrição impede que o mesmo cliente acumule duas senhas em espera na mesma fila.
- **Guichê e atendente.** Índices únicos parciais limitam cada guichê e cada atendente a uma chamada pendente ou aberta. A conclusão libera ambos na mesma transação.
- **Chamada idempotente.** Atendimentos grava a operação antes do gRPC. Filas guarda o resultado associado ao identificador, inclusive quando a fila está vazia. Se a resposta se perder, um processo de recuperação repete a reserva com o mesmo identificador.
- **Transactional Outbox.** Filas e Atendimentos gravam a mudança de estado e o evento na mesma transação. O publicador remove o evento pendente depois da confirmação do RabbitMQ. Entregas repetidas são possíveis. O relatório deduplica pelo identificador do evento.
- **Atualização do navegador.** O Socket.IO envia os avisos privados para a sala do usuário autenticado. Uma mensagem de mudança da fila dispara uma releitura por REST. Ao reconectar, a interface recupera posições e atendimentos atuais. Os avisos instantâneos só são exibidos enquanto o cliente está conectado.
- **Réplicas.** As instâncias de Relatórios e Notificações dividem o consumo de suas filas duráveis. Cada instância do frontend recebe uma cópia dos avisos para os seus clientes. O Compose local usa uma instância de PostgreSQL e uma de RabbitMQ.

Para experimentar réplicas de aplicação, execute `docker compose up -d --scale filas=2 --scale atendimentos=2 --scale relatorios=2 --scale notificacoes=2`.

## Rotas principais

As respostas usam JSON. O login devolve `token` e `usuario`. As demais rotas protegidas recebem `Authorization: Bearer <token>`.

| Método e rota | Uso |
| --- | --- |
| `POST /api/usuarios`, `POST /api/usuarios/login` | Cadastro público e login |
| `GET /api/usuarios/me`, `PUT /api/usuarios/me` | Consultar o perfil ou atualizar o nome e renovar a sessão |
| `POST /api/usuarios/atendentes` | Cadastrar um atendente como gestor |
| `GET /api/filas`, `POST /api/filas`, `PUT /api/filas/{id}` | Listar, criar e renomear filas |
| `POST /api/filas/{id}/senhas`, `GET /api/filas/minhas-senhas` | Retirar uma senha e acompanhar posição e guichê |
| `GET /api/filas/{id}/espera` | Ver até 100 pessoas aguardando, em ordem |
| `GET /api/atendimentos/guiches`, `POST /api/atendimentos/guiches` | Consultar ocupação e cadastrar guichês |
| `POST /api/atendimentos/chamadas` | Chamar com `filaId`, `guicheId` e um UUID em `operacaoId`. Reenvios da mesma chamada devem reutilizar o UUID |
| `POST /api/atendimentos/{id}/conclusao` | Concluir a chamada do próprio atendente |
| `GET /api/atendimentos` | Consultar o histórico recente. Clientes veem os próprios registros |
| `GET /api/relatorios?filaId={id}` | Consultar indicadores da equipe. O filtro de fila é opcional |

## Verificação

Para compilar a solução fora do Docker, use `dotnet build Plataforma.sln -c Release` com um SDK compatível com .NET 8.

O teste de integração acessa a aplicação pelo gateway e usa clientes Socket.IO reais. Ele cria contas, fila, guichês e atendimentos de teste identificados por um sufixo aleatório. Execute contra um ambiente de demonstração ou de teste.

```powershell
cd frontend
npm ci
npm run test:e2e
```

O teste usa Node.js 22, a porta 8080 e a conta de gestão do exemplo. Para outra instância, configure `BASE_URL`, `ADMIN_EMAIL` e `ADMIN_PASSWORD` no ambiente do processo de teste.
