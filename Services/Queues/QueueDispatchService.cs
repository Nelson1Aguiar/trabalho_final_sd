using Contracts.Queues;
using Dapper;
using Grpc.Core;
using Infrastructure;
using Npgsql;

namespace Queues;

public sealed class QueueDispatchService(Observability.LogWriter events, NpgsqlDataSource dataSource) : QueueDispatch.QueueDispatchBase
{
    public override async Task<ReservedTicket> CallNext(CallRequest dispatchRequest, ServerCallContext context)
    {
        if (!Guid.TryParse(dispatchRequest.QueueId, out var queueId) || !Guid.TryParse(dispatchRequest.OperationId, out var operationId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid identifier."));

        await using var db = await dataSource.OpenConnectionAsync(context.CancellationToken);
        await using var tx = await db.BeginTransactionAsync();
        var queueRecord = await db.QuerySingleOrDefaultAsync<Guid?>(
            "select id from queues where id = @queueId and deleted_at is null for update", new { queueId }, tx);
        if (queueRecord is null) throw new RpcException(new Status(StatusCode.NotFound, "Queue not found."));

        var reservation = await db.QuerySingleOrDefaultAsync<Reservation>("""
            select case when deleted_at is null then ticket_id end as ticket_id
            from reservations where operation_id = @operationId
            """, new { operationId }, tx);
        if (reservation is not null)
        {
            var previous = reservation.TicketId.HasValue ? await db.QuerySingleOrDefaultAsync<Ticket>(
                $"select {Tickets.Columns} from tickets where id = @TicketId and deleted_at is null", reservation, tx) : null;
            return Response(previous);
        }

        var call = await db.QuerySingleOrDefaultAsync<Ticket>($"""
            update tickets set called_at = clock_timestamp(), counter = @counter where id = (
                select id from tickets
                where queue_id = @queueId and called_at is null and deleted_at is null
                order by number limit 1 for update
            ) returning {Tickets.Columns}
            """, new { queueId, dispatchRequest.Counter }, tx);
        await db.ExecuteAsync("insert into reservations (operation_id, queue_id, ticket_id) values (@operationId, @queueId, @ticketId)",
            new { operationId, queueId, ticketId = call?.Id }, tx);
        if (call is not null)
        {
            var next = await db.QuerySingleOrDefaultAsync<Ticket>($"""
                select {Tickets.Columns} from tickets
                where queue_id = @queueId and called_at is null and deleted_at is null
                order by number limit 1
                """, new { queueId }, tx);
            await Outbox.Enqueue(db, tx, new(Guid.NewGuid(), "ticket.called", queueId, call.CalledAt!.Value,
                call.Id, call.UserId, call.Code, next?.UserId, next?.Code, dispatchRequest.Counter));
        }
        await tx.CommitAsync();
        if (call != null) events.Record("info", "ticket.called", $"Ticket {call.Id}");
        return Response(call);
    }

    private record Reservation(Guid? TicketId);

    private static ReservedTicket Response(Ticket? ticket) => ticket is null ? new() : new()
    {
        Found = true, TicketId = ticket.Id.ToString(), UserId = ticket.UserId.ToString(), Code = ticket.Code,
        IssuedAtMs = new DateTimeOffset(ticket.IssuedAt).ToUnixTimeMilliseconds(),
        CalledAtMs = new DateTimeOffset(ticket.CalledAt!.Value).ToUnixTimeMilliseconds()
    };
}
