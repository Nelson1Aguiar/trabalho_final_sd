using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Observability;

public sealed record LogEntry(Guid Id, DateTimeOffset Timestamp, string Service, string Level,
    string Category, string Message, string? TraceId, string? ExceptionType,
    string? Method = null, string? Route = null, int? Status = null, double? DurationMs = null);

public static class ApplicationLogging
{
    public static void AddApplicationLogging(this WebApplicationBuilder builder)
    {
        var writer = new LogWriter(builder.Environment.ApplicationName, builder.Configuration);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(writer);
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        builder.Logging.AddFilter("System", LogLevel.Warning);
        builder.Logging.AddFilter("Yarp", LogLevel.Warning);
        builder.Services.AddSingleton(writer);
        builder.Services.AddHostedService(_ => writer);
    }

    public static async Task RunObservedAsync(this WebApplication app, Func<Task>? initialize = null)
    {
        var writer = app.Services.GetRequiredService<LogWriter>();
        try
        {
            if (initialize != null) await initialize();
            await app.RunAsync();
        }
        catch (Exception error)
        {
            await writer.ReportFatalAsync(error);
            Environment.ExitCode = 1;
        }
    }

    public static void ObserveRequests(this WebApplication app)
    {
        var writer = app.Services.GetRequiredService<LogWriter>();
        app.Lifetime.ApplicationStarted.Register(() => writer.Record("info", "Host", "Service started"));
        app.Lifetime.ApplicationStopping.Register(() => writer.Record("info", "Host", "Service stopping"));
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/internal/logs" || context.Request.Path == "/health")
            {
                await next(context);
                return;
            }
            var start = Stopwatch.GetTimestamp();
            Exception? failure = null;
            try { await next(context); }
            catch (Exception ex) { failure = ex; throw; }
            finally
            {
                var status = failure == null ? context.Response.StatusCode : 500;
                var endpoint = context.GetEndpoint() as RouteEndpoint;
                writer.Record(status >= 500 ? "error" : status >= 400 ? "warn" : "info",
                    "HTTP", "Request completed", failure, context.Request.Method,
                    endpoint?.RoutePattern.RawText, status, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        });
    }
}

public sealed class LogWriter : BackgroundService, ILoggerProvider
{
    private readonly Channel<LogEntry> queue = Channel.CreateBounded<LogEntry>(2048);
    private readonly string service;
    private readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(4) };
    private readonly Uri endpoint;
    private long dropped;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public LogWriter(string service, IConfiguration config)
    {
        this.service = service;
        endpoint = new Uri(config["Observability:Endpoint"] ?? "http://reports:8080/internal/logs");
        client.DefaultRequestHeaders.Add("X-Log-Key", config["Observability:Key"] ?? "local-example-log-key");
    }

    public ILogger CreateLogger(string categoryName) => new ServiceLogger(this, categoryName);

    public void Record(string level, string category, string message, Exception? error = null,
        string? method = null, string? route = null, int? status = null, double? durationMs = null)
    {
        var entry = new LogEntry(Guid.NewGuid(), DateTimeOffset.UtcNow, service, level, category, message,
            Activity.Current?.TraceId.ToString(), error?.GetType().Name, method, route, status, durationMs);
        WriteConsole(entry);
        if (!queue.Writer.TryWrite(entry)) Interlocked.Increment(ref dropped);
    }

    public async Task ReportFatalAsync(Exception error)
    {
        var entry = new LogEntry(Guid.NewGuid(), DateTimeOffset.UtcNow, service, "critical", "Host",
            "Service terminated unexpectedly", Activity.Current?.TraceId.ToString(), error.GetType().Name);
        WriteConsole(entry);
        try
        {
            using var response = await client.PostAsJsonAsync(endpoint, new[] { entry });
            response.EnsureSuccessStatusCode();
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) { }
    }

    private static void WriteConsole(LogEntry entry) =>
        (entry.Level is "error" or "critical" ? Console.Error : Console.Out).WriteLine(JsonSerializer.Serialize(entry, Json));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<LogEntry>(64);
        while (await queue.Reader.WaitToReadAsync(stoppingToken))
        {
            while (batch.Count < 64 && queue.Reader.TryRead(out var entry)) batch.Add(entry);
            var failures = 0;
            while (batch.Count > 0)
            {
                try
                {
                    using var response = await client.PostAsJsonAsync(endpoint, batch, stoppingToken);
                    if ((int)response.StatusCode is 400 or 413 or 415)
                    {
                        WriteConsole(new(Guid.NewGuid(), DateTimeOffset.UtcNow, service, "error", "Observability",
                            $"Collector rejected {batch.Count} log entries (HTTP {(int)response.StatusCode})", null, null));
                        batch.Clear();
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    batch.Clear();
                    var lost = Interlocked.Exchange(ref dropped, 0);
                    if (lost > 0) Record("warn", "Observability", $"Database log queue overflow: {lost} entries");
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    if (++failures == 1)
                        WriteConsole(new(Guid.NewGuid(), DateTimeOffset.UtcNow, service, "error", "Observability",
                            "Log collector unavailable; retrying batch", null, ex.GetType().Name));
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(failures, 10)), stoppingToken);
                }
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        queue.Writer.TryComplete();
        if (ExecuteTask != null)
            await Task.WhenAny(ExecuteTask, Task.Delay(TimeSpan.FromSeconds(4), cancellationToken));
        await base.StopAsync(cancellationToken);
    }

    private sealed class ServiceLogger(LogWriter writer, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level is >= LogLevel.Information and <= LogLevel.Critical;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            var template = (state as IEnumerable<KeyValuePair<string, object?>>)?
                .FirstOrDefault(pair => pair.Key == "{OriginalFormat}").Value as string;
            var severity = level switch { LogLevel.Warning => "warn", LogLevel.Error => "error",
                LogLevel.Critical => "critical", _ => "info" };
            writer.Record(severity, category, template ?? id.Name ?? $"Event {id.Id}", exception);
        }
    }
}
