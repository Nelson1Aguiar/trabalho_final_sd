using Infraestrutura;
using Notificacoes;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<Mensageria>();
builder.Services.AddHostedService<DistribuirAvisos>();
var app = builder.Build();
app.MapGet("/health", () => Results.Ok());
app.Run();
