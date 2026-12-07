using Observability;
using Infrastructure;
using Notifications;

var builder = WebApplication.CreateBuilder(args);
builder.AddApplicationLogging();
builder.Services.AddSingleton<MessageBroker>();
builder.Services.AddHostedService<NoticeDispatcher>();
var app = builder.Build();
app.ObserveRequests();
app.MapGet("/health", () => Results.Ok());
await app.RunObservedAsync();
