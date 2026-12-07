using Observability;
using System.Security.Claims;
using Visits;
using Contracts.Queues;
using Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.AddApplicationLogging();
builder.AddApiServices();
builder.Services.AddGrpcClient<QueueDispatch.QueueDispatchClient>(options =>
    options.Address = new Uri(builder.Configuration.RequiredValue("QueuesGrpc")));
builder.Services.AddSingleton<VisitCalls>();
builder.Services.AddSingleton<Counters>();
builder.Services.AddSingleton<MessageBroker>();
builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddHostedService<PendingCallWorker>();
var app = builder.Build();
app.ObserveRequests();
var api = app.MapGroup("/api/visits").RequireAuthorization();
api.MapGet("/", (ClaimsPrincipal user, VisitCalls calls) => calls.History(user));
api.MapGet("/counters", (Counters counters) => counters.List()).RequireAuthorization(Platform.Staff);
api.MapPost("/counters", (CounterNameRequest request, Counters counters) => counters.Create(request)).RequireAuthorization(Platform.Management);
api.MapPut("/counters/{id:guid}", (Guid id, CounterNameRequest request, Counters counters) => counters.Rename(id, request))
    .RequireAuthorization(Platform.Management);
api.MapDelete("/counters/{id:guid}", (Guid id, Counters counters) => counters.Delete(id))
    .RequireAuthorization(Platform.Management);
api.MapPost("/calls", (DispatchRequest dispatchRequest, ClaimsPrincipal user, VisitCalls calls, CancellationToken ct) =>
    calls.CallNext(dispatchRequest, user, ct)).RequireAuthorization(Platform.Staff);
api.MapPost("/{id:guid}/complete", (Guid id, ClaimsPrincipal user, VisitCalls calls) =>
    calls.Complete(id, user.UserId())).RequireAuthorization(Platform.Staff);
await app.RunObservedAsync(async () =>
{
    await app.InitializeApi(useOutbox: true);
});
