using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Observability;

public sealed class LogRetention(NpgsqlDataSource db, IConfiguration config, ILogger<LogRetention> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int days = config.GetValue("Observability:RetentionDays", 14);
        if (days < 1) throw new InvalidOperationException("Observability:RetentionDays must be positive.");

        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                var cutoff = DateTime.UtcNow.AddDays(-days);
                await using var connection = await db.OpenConnectionAsync(stoppingToken);
                await Prune(connection, "application_logs", cutoff, stoppingToken);
                if (await connection.ExecuteScalarAsync<bool>("select to_regclass('public.retired_gateway_logs') is not null"))
                    await Prune(connection, "retired_gateway_logs", cutoff, stoppingToken);
            }
            catch (NpgsqlException error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(error, "Could not prune expired application logs");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private static async Task Prune(NpgsqlConnection connection, string table, DateTime cutoff, CancellationToken ct)
    {
        // Only the two fixed table names above are used here.
        var sql = $"""
            delete from public.{table} where id in (
                select id from public.{table} where occurred_at < @cutoff
                order by occurred_at limit 1000 for update skip locked
            )
            """;
        while (await connection.ExecuteAsync(new CommandDefinition(sql, new { cutoff }, cancellationToken: ct)) == 1000)
            ct.ThrowIfCancellationRequested();
    }
}
