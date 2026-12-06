using System.Security.Claims;
using Filas;
using Infraestrutura;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(server =>
{
    server.ListenAnyIP(builder.Configuration.GetValue("HTTP_PORT", 8080), port => port.Protocols = HttpProtocols.Http1);
    server.ListenAnyIP(builder.Configuration.GetValue("GRPC_PORT", 8081), port => port.Protocols = HttpProtocols.Http2);
});
builder.AdicionarApi("filas");
builder.Services.AddGrpc();
builder.Services.AddSingleton<Catalogo>();
builder.Services.AddSingleton<Senhas>();
builder.Services.AddSingleton<Mensageria>();
builder.Services.AddHostedService<PublicadorOutbox>();
var app = builder.Build();
await app.PrepararApi(comEventos: true);
app.MapGrpcService<OrdemDaFilaRpc>();

var filas = app.MapGroup("/api/filas").RequireAuthorization();
filas.MapGet("/", (Catalogo catalogo) => catalogo.Listar());
filas.MapPost("/", (DadosFila dados, Catalogo catalogo) => catalogo.Criar(dados)).RequireAuthorization(Plataforma.Gestao);
filas.MapPut("/{id:guid}", (Guid id, NomeFila dados, Catalogo catalogo) => catalogo.Renomear(id, dados))
    .RequireAuthorization(Plataforma.Gestao);
filas.MapPost("/{id:guid}/senhas", (Guid id, ClaimsPrincipal usuario, Senhas senhas) =>
    senhas.Emitir(id, usuario.UsuarioId(), usuario.Identity!.Name!));
filas.MapGet("/minhas-senhas", (ClaimsPrincipal usuario, Senhas senhas) => senhas.Minhas(usuario.UsuarioId()));
filas.MapGet("/{id:guid}/espera", (Guid id, Senhas senhas) => senhas.Espera(id)).RequireAuthorization(Plataforma.Equipe);
app.Run();
