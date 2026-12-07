using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Npgsql;
using Observability;

namespace Reports;

public static class ApplicationLogs
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapApplicationLogs(this WebApplication app)
    {
        var expectedKey = Hash(app.Configuration["Observability:Key"] ?? "local-example-log-key");
        app.MapPost("/internal/logs", async (HttpContext context, NpgsqlDataSource db, CancellationToken ct) =>
        {
            if (!CryptographicOperations.FixedTimeEquals(expectedKey, Hash(context.Request.Headers["X-Log-Key"].ToString())))
                return Results.Unauthorized();

            if (!context.Request.HasJsonContentType()) return Results.StatusCode(415);

            LogEntry[]? batch;
            try { batch = await context.Request.ReadFromJsonAsync<LogEntry[]>(ct); }
            catch (JsonException) { return Results.BadRequest(); }

            if (batch is not { Length: > 0 and <= 64 } || batch.Any(entry => !Valid(entry)))
                return Results.BadRequest();

            try
            {
                await using var connection = await db.OpenConnectionAsync(ct);
                await connection.ExecuteAsync(new CommandDefinition("""
                    insert into application_logs
                        (id, occurred_at, service, level, category, message, trace_id, exception_type, method, route, status, duration_ms)
                    select id, timestamp, service, level, category, message, "traceId", "exceptionType", method, route, status, "durationMs"
                    from jsonb_to_recordset(cast(@payload as jsonb)) as log(
                        id uuid, timestamp timestamptz, service text, level text, category text, message text,
                        "traceId" text, "exceptionType" text, method text, route text, status int, "durationMs" double precision)
                    on conflict (id) do nothing
                    """, new { payload = JsonSerializer.Serialize(batch, Json) }, cancellationToken: ct));
                return Results.NoContent();
            }
            catch (NpgsqlException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(512 * 1024));
    }

    private static bool Valid(LogEntry? entry) =>
        entry != null && entry.Id != Guid.Empty && entry.Timestamp != default &&
        entry.Level is "info" or "warn" or "error" or "critical" &&
        entry.Service is { Length: > 0 and <= 80 } && entry.Category is { Length: > 0 and <= 256 } &&
        entry.Message is { Length: > 0 and <= 2048 };

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
