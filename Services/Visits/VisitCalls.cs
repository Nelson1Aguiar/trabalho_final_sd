using System.Security.Claims;
using Contracts.Queues;
using Dapper;
using Grpc.Core;
using Infrastructure;
using Npgsql;

namespace Visits;

public record DispatchRequest(Guid OperationId, Guid QueueId, Guid CounterId);
public record Visit(Guid Id, Guid CounterId, string Counter, Guid QueueId, Guid AgentId, string Agent,
    string Status, Guid? TicketId, Guid? CustomerId, string? Code, DateTime? CalledAt, DateTime? CompletedAt);

public sealed class VisitCalls(Observability.LogWriter events, NpgsqlDataSource dataSource, QueueDispatch.QueueDispatchClient queues, ILogger<VisitCalls> log)
{
    private const string Columns = """
        id, counter_id, counter, queue_id, agent_id, agent, status, ticket_id, customer_id, code, called_at, completed_at
        """;

    public async Task<IResult> CallNext(DispatchRequest dispatchRequest, ClaimsPrincipal user, CancellationToken ct)
    {
        if (dispatchRequest.OperationId == Guid.Empty || dispatchRequest.QueueId == Guid.Empty)
            return Results.BadRequest(new { code = "invalid_call", error = "Provide the queue ID and operation ID." });
        await using var db = await dataSource.OpenConnectionAsync(ct);
        var agentId = user.UserId();
        await db.ExecuteAsync("""
            insert into visits (id, counter_id, counter, queue_id, agent_id, agent, status)
            select @OperationId, id, name, @QueueId, @agentId, @name, 'pending'
            from counters where id = @CounterId and deleted_at is null for share
            on conflict do nothing
            """, new { dispatchRequest.OperationId, dispatchRequest.CounterId, dispatchRequest.QueueId, agentId, name = user.Identity!.Name });
        var call = await FindById(db, dispatchRequest.OperationId);
        if (call is null && !await db.ExecuteScalarAsync<bool>(
            "select exists(select 1 from counters where id = @CounterId and deleted_at is null)", dispatchRequest))
            return Results.NotFound(new { code = "counter_not_found", error = "Counter not found." });
        if (call is null || call.AgentId != agentId || call.QueueId != dispatchRequest.QueueId ||
            call.CounterId != dispatchRequest.CounterId)
            return Results.Conflict(new { code = "call_already_active", error = "The counter or agent already has an active call." });

        if (call.Status == "pending")
        {
            try
            {
                call = await Resolve(db, dispatchRequest.OperationId, ct);
                if (call is null) return Results.NotFound();
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
            {
                log.LogWarning("Reservation {OperationId} is waiting for the queue service.", dispatchRequest.OperationId);
                return Results.Accepted("/api/visits", call);
            }
        }
        return call.Status switch
        {
            "empty" => Results.Conflict(new { code = "queue_empty", error = "The queue is empty." }),
            "invalid" => Results.NotFound(new { code = "queue_not_found", error = "Queue not found." }),
            _ => Results.Ok(call)
        };
    }

    public async Task<Visit?> Resolve(NpgsqlConnection db, Guid id, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        var call = await db.QuerySingleOrDefaultAsync<Visit>(
            $"select {Columns} from visits where id = @id and deleted_at is null for update", new { id }, tx);
        if (call is null || call.Status != "pending") return call;

        ReservedTicket ticket;
        try
        {
            ticket = await queues.CallNextAsync(new CallRequest
            {
                OperationId = id.ToString(), QueueId = call.QueueId.ToString(), Counter = call.Counter
            }, deadline: DateTime.UtcNow.AddSeconds(4), cancellationToken: ct);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            await db.ExecuteAsync("update visits set status = 'invalid' where id = @id", new { id }, tx);
            await tx.CommitAsync(ct);
            return call with { Status = "invalid" };
        }

        if (!ticket.Found)
        {
            await db.ExecuteAsync("update visits set status = 'empty' where id = @id", new { id }, tx);
            await tx.CommitAsync(ct);
            return call with { Status = "empty" };
        }

        var ticketId = Guid.Parse(ticket.TicketId);
        var customerId = Guid.Parse(ticket.UserId);
        var calledAt = DateTimeOffset.FromUnixTimeMilliseconds(ticket.CalledAtMs).UtcDateTime;
        var visit = await db.QuerySingleAsync<Visit>($"""
            update visits set status = 'open', ticket_id = @ticketId, customer_id = @customerId,
                code = @code, called_at = @calledAt where id = @id returning {Columns}
            """, new { id, ticketId, customerId, ticket.Code, calledAt }, tx);
        await Outbox.Enqueue(db, tx, new(Guid.NewGuid(), "visit.started", call.QueueId, calledAt, ticketId,
            customerId, ticket.Code, Counter: call.Counter, AgentId: call.AgentId, Agent: call.Agent,
            IssuedAt: DateTimeOffset.FromUnixTimeMilliseconds(ticket.IssuedAtMs).UtcDateTime));
        await tx.CommitAsync(ct);
        events.Record("info", "visit.started", $"Ticket {ticketId}");
        return visit;
    }

    public async Task<IResult> Complete(Guid id, Guid agentId)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var current = await db.QuerySingleOrDefaultAsync<Visit>(
            $"select {Columns} from visits where id = @id and agent_id = @agentId and deleted_at is null for update",
            new { id, agentId }, tx);
        if (current is null) return Results.NotFound();
        if (current.Status == "completed") return Results.Ok(current);
        if (current.Status != "open") return Results.Conflict(new { code = "visit_not_open", error = "The visit is not open yet." });
        var visit = await db.QuerySingleAsync<Visit>($"""
            update visits set status = 'completed', completed_at = clock_timestamp()
            where id = @id returning {Columns}
            """, new { id }, tx);
        await Outbox.Enqueue(db, tx, new(Guid.NewGuid(), "visit.completed", visit.QueueId,
            visit.CompletedAt!.Value, visit.TicketId, visit.CustomerId, visit.Code,
            Counter: visit.Counter, AgentId: agentId, Agent: visit.Agent));
        await tx.CommitAsync();
        events.Record("info", "visit.completed", $"Ticket {visit.TicketId}");
        return Results.Ok(visit);
    }

    public async Task<IEnumerable<Visit>> History(ClaimsPrincipal user)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        return await db.QueryAsync<Visit>($"""
            select {Columns} from visits
            where deleted_at is null and (status in ('open', 'completed') or (status = 'pending' and agent_id = @id))
                and (@staff or customer_id = @id)
            order by (agent_id = @id and status in ('open','pending')) desc, created_at desc limit 100
            """, new { id = user.UserId(), staff = user.IsInRole("manager") || user.IsInRole("agent") });
    }

    private static Task<Visit?> FindById(NpgsqlConnection db, Guid id) =>
        db.QuerySingleOrDefaultAsync<Visit>($"select {Columns} from visits where id = @id and deleted_at is null", new { id });
}
