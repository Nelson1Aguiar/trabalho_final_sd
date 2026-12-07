using Dapper;
using Infrastructure;
using Npgsql;

namespace Queues;

public record Ticket(Guid Id, Guid QueueId, Guid UserId, string Code, DateTime IssuedAt,
    DateTime? CalledAt, string? Counter);
public record TicketStatus(Guid Id, Guid QueueId, string Queue, string Code, DateTime IssuedAt,
    DateTime? CalledAt, string? Counter, long? Position);
public record WaitingCustomer(string Code, string Name, DateTime IssuedAt);

public sealed class Tickets(Observability.LogWriter events, NpgsqlDataSource dataSource)
{
    internal const string Columns = "id, queue_id, user_id, code, issued_at, called_at, counter";

    public async Task<IResult> Issue(Guid queueId, Guid userId, string name)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var prefix = await db.QuerySingleOrDefaultAsync<string>("select prefix from queues where id = @queueId and deleted_at is null for update",
            new { queueId }, tx);
        if (prefix is null) return Results.NotFound();
        var existing = await db.QuerySingleOrDefaultAsync<Ticket>($"""
            select {Columns} from tickets
            where queue_id = @queueId and user_id = @userId and deleted_at is null and called_at is null
            """, new { queueId, userId }, tx);
        if (existing is not null) return Results.Ok(existing);

        var number = await db.QuerySingleAsync<int>(
            "update queues set last_number = last_number + 1 where id = @queueId returning last_number", new { queueId }, tx);
        var code = $"{prefix}-{number:D3}";
        var ticket = await db.QuerySingleAsync<Ticket>($"""
            insert into tickets (queue_id, user_id, customer_name, number, code)
            values (@queueId, @userId, @name, @number, @code) returning {Columns}
            """, new { queueId, userId, name, number, code }, tx);
        var first = await db.ExecuteScalarAsync<bool>("""
            select not exists (
                select 1 from tickets where queue_id = @queueId and number < @number
                    and deleted_at is null and called_at is null
            )
            """, new { queueId, number }, tx);
        await Outbox.Enqueue(db, tx, new(Guid.NewGuid(), "ticket.issued", queueId, ticket.IssuedAt, ticket.Id,
            userId, code, first ? userId : null, first ? code : null));
        await tx.CommitAsync();
        events.Record("info", "ticket.issued", $"Ticket {ticket.Id}");
        return Results.Created("/api/queues/my-tickets", ticket);
    }

    public async Task<IEnumerable<TicketStatus>> ForUser(Guid userId)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        return await db.QueryAsync<TicketStatus>("""
            select t.id, t.queue_id, q.name as queue, t.code, t.issued_at, t.called_at, t.counter,
                case when t.called_at is null then (select count(*) from tickets earlier
                    where earlier.queue_id = t.queue_id and earlier.number <= t.number
                        and earlier.deleted_at is null and earlier.called_at is null)
                end as position
            from tickets t join queues q on q.id = t.queue_id
            where t.user_id = @userId and t.deleted_at is null and q.deleted_at is null
            order by (t.called_at is null) desc, t.issued_at desc limit 100
            """, new { userId });
    }

    public async Task<IEnumerable<WaitingCustomer>> WaitingList(Guid queueId)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        return await db.QueryAsync<WaitingCustomer>("""
            select code, customer_name as name, issued_at from tickets
            where queue_id = @queueId and deleted_at is null and called_at is null
                and exists (select 1 from queues where id = @queueId and deleted_at is null)
            order by number limit 100
            """, new { queueId });
    }
}
