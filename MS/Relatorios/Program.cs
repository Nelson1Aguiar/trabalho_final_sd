using Infraestrutura;
using Relatorios;

var builder = WebApplication.CreateBuilder(args);
builder.AdicionarApi("relatorios");
builder.Services.AddSingleton<Mensageria>();
builder.Services.AddHostedService<ProjetarEventos>();
builder.Services.AddSingleton<Indicadores>();
var app = builder.Build();
await app.PrepararApi();
app.MapGet("/api/relatorios", (Guid? filaId, Indicadores indicadores) => indicadores.Consultar(filaId))
    .RequireAuthorization(Plataforma.Equipe);
app.Run();
