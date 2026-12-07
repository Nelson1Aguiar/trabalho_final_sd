using Observability;
var builder = WebApplication.CreateBuilder(args);
builder.AddApplicationLogging();
builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = 16 * 1024);
builder.Services.AddHttpForwarder();

var app = builder.Build();
app.ObserveRequests();
var services = app.Configuration.GetRequiredSection("Services").Get<Dictionary<string, string>>()!;
var frontend = app.Configuration.GetRequiredSection("Frontend").Value!;
var notificationSockets = app.Configuration.GetRequiredSection("NotificationSockets").Value!;

app.UseWebSockets();
app.MapGet("/health", () => Results.Ok());
app.MapGet("/api", () => new { name = "Queue Desk", resources = services.Keys.Select(name => $"/api/{name}") });

foreach (var (name, address) in services)
{
    app.MapForwarder($"/api/{name}/{{**path}}", address);
}

app.Map("/api/{**path}", () => Results.NotFound());
app.MapForwarder("/socket.io/{**path}", notificationSockets);
app.MapForwarder("/{**path}", frontend);
await app.RunObservedAsync();
