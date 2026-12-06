using System.Security.Claims;
using Infraestrutura;
using Microsoft.AspNetCore.Identity;
using Usuarios;

var builder = WebApplication.CreateBuilder(args);
builder.AdicionarApi("usuarios");
builder.Services.AddSingleton<PasswordHasher<string>>();
builder.Services.AddSingleton<Contas>();
var app = builder.Build();
await app.PrepararApi();
await app.Services.GetRequiredService<Contas>().CriarGestorInicial();

var contas = app.MapGroup("/api/usuarios");
contas.MapPost("/", (Cadastro dados, Contas servico) => servico.Cadastrar(dados, "cliente"));
contas.MapPost("/login", (Credenciais dados, Contas servico) => servico.Entrar(dados));
contas.MapPost("/atendentes", (Cadastro dados, Contas servico) => servico.Cadastrar(dados, "atendente"))
    .RequireAuthorization(Plataforma.Gestao);
contas.MapGet("/me", (ClaimsPrincipal usuario, Contas servico) => servico.PerfilAtual(usuario)).RequireAuthorization();
contas.MapPut("/me", (Perfil dados, ClaimsPrincipal usuario, Contas servico) => servico.Renomear(dados, usuario))
    .RequireAuthorization();
app.Run();
