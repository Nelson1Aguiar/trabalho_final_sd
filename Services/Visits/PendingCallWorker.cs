using Dapper;
using Npgsql;

namespace Visits;

public sealed class PendingCallWorker(NpgsqlDataSource dataSource, VisitCalls calls, ILogger<PendingCallWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var db = await dataSource.OpenConnectionAsync(ct);
                var ids = await db.QueryAsync<Guid>("""
                    select id from visits where status = 'pending' and deleted_at is null
                    and created_at < now() - interval '5 seconds' order by created_at limit 20
                    """);
                foreach (var id in ids) await calls.Resolve(db, id, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Failed to recover pending calls.");
            }
        }
    }
}
