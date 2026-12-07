using Observability;
using Infrastructure;
using Reports;

var builder = WebApplication.CreateBuilder(args);
builder.AddApplicationLogging();
builder.AddApiServices();
builder.Services.AddSingleton<MessageBroker>();
builder.Services.AddHostedService<ReportProjection>();
builder.Services.AddSingleton<ReportMetrics>();
builder.Services.AddHostedService<LogRetention>();
var app = builder.Build();
app.ObserveRequests();
app.MapApplicationLogs();
app.MapGet("/api/reports", (Guid? queueId, ReportMetrics reportMetrics) => reportMetrics.GetMetrics(queueId))
    .RequireAuthorization(Platform.Staff);
await app.RunObservedAsync(async () =>
{
    await app.InitializeApi();
});

