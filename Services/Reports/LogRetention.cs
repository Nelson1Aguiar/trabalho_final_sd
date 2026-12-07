using Dapper;
using Npgsql;

namespace Reports;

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
                const string sql = """
                    delete from application_logs where id in (
                        select id from application_logs where occurred_at < @cutoff
                        order by occurred_at limit 1000 for update skip locked
                    )
                    """;
                while (await connection.ExecuteAsync(new CommandDefinition(sql, new { cutoff },
                    cancellationToken: stoppingToken)) == 1000)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                }
            }
            catch (NpgsqlException error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(error, "Could not prune expired application logs");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
