using Observability;
using System.Security.Claims;
using Queues;
using Infrastructure;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);
builder.AddApplicationLogging();
builder.WebHost.ConfigureKestrel(server =>
{
    server.ListenAnyIP(builder.Configuration.GetRequiredSection("Ports:Http").Get<int>(), port => port.Protocols = HttpProtocols.Http1);
    server.ListenAnyIP(builder.Configuration.GetRequiredSection("Ports:Grpc").Get<int>(), port => port.Protocols = HttpProtocols.Http2);
});
builder.AddApiServices();
builder.Services.AddGrpc();
builder.Services.AddSingleton<QueueCatalog>();
builder.Services.AddSingleton<Tickets>();
builder.Services.AddSingleton<MessageBroker>();
builder.Services.AddHostedService<OutboxPublisher>();
var app = builder.Build();
app.ObserveRequests();
app.MapGrpcService<QueueDispatchService>();

var queues = app.MapGroup("/api/queues").RequireAuthorization();
queues.MapGet("/", (QueueCatalog queueCatalog) => queueCatalog.List());
queues.MapDelete("/{id:guid}", (Guid id, QueueCatalog queues) => queues.Delete(id))
    .RequireAuthorization(Platform.Management);
queues.MapPost("/", (CreateQueueRequest request, QueueCatalog queueCatalog) => queueCatalog.Create(request)).RequireAuthorization(Platform.Management);
queues.MapPut("/{id:guid}", (Guid id, RenameQueueRequest request, QueueCatalog queueCatalog) => queueCatalog.Rename(id, request))
    .RequireAuthorization(Platform.Management);
queues.MapPost("/{id:guid}/tickets", (Guid id, ClaimsPrincipal user, Tickets tickets) =>
    tickets.Issue(id, user.UserId(), user.Identity!.Name!));
queues.MapGet("/my-tickets", (ClaimsPrincipal user, Tickets tickets) => tickets.ForUser(user.UserId()));
queues.MapGet("/{id:guid}/waiting", (Guid id, Tickets tickets) => tickets.WaitingList(id)).RequireAuthorization(Platform.Staff);
await app.RunObservedAsync(async () =>
{
    await app.InitializeApi(useOutbox: true);
});
