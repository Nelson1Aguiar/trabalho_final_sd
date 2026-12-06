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
            content jsonb not null
        );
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
            select sequence_id, content::text from outbox_events
            order by sequence_id limit 50 for update skip locked
            """, transaction: tx)).AsList();

        foreach (var item in batch)
        {
            var queueEvent = JsonSerializer.Deserialize<QueueEvent>(item.Content, MessageBroker.Json)!;
            await MessageBroker.Publish(channel, MessageBroker.Events, queueEvent.EventType, queueEvent, ct);
            await db.ExecuteAsync("delete from outbox_events where sequence_id = @SequenceId", item, tx);
        }
        await tx.CommitAsync(ct);
        return batch.Count > 0;
    }
}
