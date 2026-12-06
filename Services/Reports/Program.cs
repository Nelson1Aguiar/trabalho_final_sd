using Infrastructure;
using Reports;

var builder = WebApplication.CreateBuilder(args);
builder.AddApiServices("reports");
builder.Services.AddSingleton<MessageBroker>();
builder.Services.AddHostedService<ReportProjection>();
builder.Services.AddSingleton<ReportMetrics>();
var app = builder.Build();
await app.InitializeApi();
app.MapGet("/api/reports", (Guid? queueId, ReportMetrics reportMetrics) => reportMetrics.GetMetrics(queueId))
    .RequireAuthorization(Platform.Staff);
app.Run();
