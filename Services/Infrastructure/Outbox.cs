using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;

namespace Infrastructure;

public static class Outbox
{
    public const string Schema = """
        create table if not exists outbox_events (
            sequence_id bigint generated always as identity primary key,
            content jsonb not null,
            created_at timestamptz not null default statement_timestamp(),
            updated_at timestamptz not null default statement_timestamp(),
            deleted_at timestamptz
        );

        create or replace trigger outbox_events_lifecycle
        before update or delete on outbox_events
        for each row execute function maintain_record_lifecycle('sequence_id');

        create index if not exists pending_outbox_events on outbox_events (sequence_id) where deleted_at is null;
        """;

    public static Task Enqueue(NpgsqlConnection db, NpgsqlTransaction tx, QueueEvent queueEvent) =>
        db.ExecuteAsync("insert into outbox_events (content) values (cast(@json as jsonb))",
            new { json = JsonSerializer.Serialize(queueEvent, MessageBroker.Json) }, tx);
}

public sealed class OutboxPublisher(NpgsqlDataSource dataSource, MessageBroker broker, ILogger<OutboxPublisher> log)
    : BrokerWorker(broker, log)
{
    private sealed record OutboxEntry(long SequenceId, string Content);

    protected override async Task ProcessMessages(IConnection connection, IChannel channel, CancellationToken ct)
    {
        while (connection.IsOpen && !ct.IsCancellationRequested)
        {
            if (!await PublishBatch(channel, ct))
                await Task.Delay(TimeSpan.FromMilliseconds(350), ct);
        }
    }

    private async Task<bool> PublishBatch(IChannel channel, CancellationToken ct)
    {
        await using var db = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var batch = (await db.QueryAsync<OutboxEntry>("""
            select sequence_id, content::text from outbox_events where deleted_at is null
            order by sequence_id limit 50 for update skip locked
            """, transaction: tx)).AsList();

        foreach (var item in batch)
        {
            var queueEvent = JsonSerializer.Deserialize<QueueEvent>(item.Content, MessageBroker.Json)!;
            await MessageBroker.Publish(channel, MessageBroker.Events, queueEvent.EventType, queueEvent, ct);
        }
        if (batch.Count > 0)
        {
            await db.ExecuteAsync("update outbox_events set deleted_at = clock_timestamp() where sequence_id = any(@ids)",
                new { ids = batch.Select(item => item.SequenceId).ToArray() }, tx);
        }
        await tx.CommitAsync(ct);
        return batch.Count > 0;
    }
}
