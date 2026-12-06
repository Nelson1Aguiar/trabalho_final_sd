var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = 16 * 1024);
builder.Services.AddHttpForwarder();

var app = builder.Build();
var servicos = app.Configuration.GetRequiredSection("Servicos").Get<Dictionary<string, string>>()!;
var frontend = app.Configuration.GetRequiredSection("Frontend").Value!;

app.UseWebSockets();
app.MapGet("/health", () => Results.Ok());
app.MapGet("/api", () => new { nome = "Vez", recursos = servicos.Keys.Select(nome => $"/api/{nome}") });

foreach (var (nome, endereco) in servicos)
{
    app.MapForwarder($"/api/{nome}/{{**caminho}}", endereco);
}

app.Map("/api/{**caminho}", () => Results.NotFound());
app.MapForwarder("/{**caminho}", frontend);
app.Run();
