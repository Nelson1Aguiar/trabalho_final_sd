using Infrastructure;
using Notifications;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<MessageBroker>();
builder.Services.AddHostedService<NoticeDispatcher>();
var app = builder.Build();
app.MapGet("/health", () => Results.Ok());
app.Run();
