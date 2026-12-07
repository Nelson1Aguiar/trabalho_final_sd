using Dapper;
using Infrastructure;
using Npgsql;
using RabbitMQ.Client;

namespace Reports;

public sealed class ReportProjection(NpgsqlDataSource dataSource, MessageBroker broker, ILogger<ReportProjection> log)
    : Consumer(MessageBroker.Reports, broker, log)
{
    protected override async Task HandleEvent(QueueEvent queueEvent, IChannel publisher, CancellationToken ct)
    {
        if (queueEvent.EventType is not ("ticket.issued" or "visit.started" or "visit.completed")) return;
        await using var db = await dataSource.OpenConnectionAsync(ct);
        var waitSeconds = (queueEvent.OccurredAt - queueEvent.IssuedAt)?.TotalSeconds;
        await db.ExecuteAsync("""
            insert into report_events (event_id, event_type, queue_id, occurred_at, wait_seconds, agent_id, agent)
            values (@Id, @EventType, @QueueId, @OccurredAt, @waitSeconds, @AgentId, @Agent) on conflict (event_id) do nothing
            """, new { queueEvent.Id, queueEvent.EventType, queueEvent.QueueId, queueEvent.OccurredAt, waitSeconds, queueEvent.AgentId, queueEvent.Agent });
    }
}

public record Totals(long Issued, long Called, long Completed, double? AverageWaitSeconds);
public record AgentPerformance(Guid AgentId, string Agent, long Completed);

public sealed class ReportMetrics(NpgsqlDataSource dataSource)
{
    public async Task<object> GetMetrics(Guid? queueId)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var totals = await db.QuerySingleAsync<Totals>("""
            select count(*) filter (where event_type = 'ticket.issued') as issued,
                count(*) filter (where event_type = 'visit.started') as called,
                count(*) filter (where event_type = 'visit.completed') as completed,
                avg(wait_seconds) as average_wait_seconds
            from report_events where deleted_at is null and (cast(@queueId as uuid) is null or queue_id = @queueId)
            """, new { queueId }, tx);
        var staff = await db.QueryAsync<AgentPerformance>("""
            select agent_id, (array_agg(agent order by occurred_at desc))[1] as agent, count(*) as completed
            from report_events where deleted_at is null and event_type = 'visit.completed' and (cast(@queueId as uuid) is null or queue_id = @queueId)
            group by agent_id order by completed desc, agent
            """, new { queueId }, tx);
        await tx.CommitAsync();
        return new { totals, staff };
    }
}
