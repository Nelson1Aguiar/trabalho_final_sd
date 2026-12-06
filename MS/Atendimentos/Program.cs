using System.Security.Claims;
using Atendimentos;
using Contratos.Filas;
using Infraestrutura;

var builder = WebApplication.CreateBuilder(args);
builder.AdicionarApi("atendimentos");
builder.Services.AddGrpcClient<OrdemDaFila.OrdemDaFilaClient>(options =>
    options.Address = new Uri(builder.Configuration["FILAS_GRPC"] ?? "http://filas:8081"));
builder.Services.AddSingleton<Chamadas>();
builder.Services.AddSingleton<Guiches>();
builder.Services.AddSingleton<Mensageria>();
builder.Services.AddHostedService<PublicadorOutbox>();
builder.Services.AddHostedService<RecuperarChamadas>();
var app = builder.Build();
await app.PrepararApi(comEventos: true);
var api = app.MapGroup("/api/atendimentos").RequireAuthorization();
api.MapGet("/", (ClaimsPrincipal usuario, Chamadas chamadas) => chamadas.Historico(usuario));
api.MapGet("/guiches", (Guiches guiches) => guiches.Listar()).RequireAuthorization(Plataforma.Equipe);
api.MapPost("/guiches", (NomeGuiche dados, Guiches guiches) => guiches.Criar(dados)).RequireAuthorization(Plataforma.Gestao);
api.MapPost("/chamadas", (Pedido pedido, ClaimsPrincipal usuario, Chamadas chamadas, CancellationToken ct) =>
    chamadas.Chamar(pedido, usuario, ct)).RequireAuthorization(Plataforma.Equipe);
api.MapPost("/{id:guid}/conclusao", (Guid id, ClaimsPrincipal usuario, Chamadas chamadas) =>
    chamadas.Concluir(id, usuario.UsuarioId())).RequireAuthorization(Plataforma.Equipe);
app.Run();
