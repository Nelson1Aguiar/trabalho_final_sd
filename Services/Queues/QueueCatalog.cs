using System.Text.RegularExpressions;
using Dapper;
using Infrastructure;
using Npgsql;

namespace Queues;

public record CreateQueueRequest(string Name, string Prefix);
public record RenameQueueRequest(string Name);
public record Queue(Guid Id, string Name, string Prefix, long Waiting, bool CanDelete);

public sealed class QueueCatalog(NpgsqlDataSource dataSource)
{
    public async Task<IEnumerable<Queue>> List()
    {
        await using var db = await dataSource.OpenConnectionAsync();
        return await db.QueryAsync<Queue>("""
            select q.id, q.name, q.prefix, count(t.id) as waiting,
                not exists (select 1 from tickets issued where issued.queue_id = q.id) as can_delete
            from queues q
            left join tickets t on t.queue_id = q.id and t.called_at is null and t.deleted_at is null
            where q.deleted_at is null
            group by q.id order by q.name
            """);
    }

    public async Task<IResult> Create(CreateQueueRequest request)
    {
        if (!Platform.IsValidName(request.Name))
            return Results.BadRequest(new { code = "invalid_name", error = "The name must be between 2 and 80 characters." });
        var prefix = request.Prefix?.Trim() ?? "";
        if (!Regex.IsMatch(prefix, "^[A-Za-z0-9]{1,5}$"))
            return Results.BadRequest(new { code = "invalid_prefix", error = "The prefix must be 1 to 5 ASCII letters or digits." });
        prefix = prefix.ToUpperInvariant();
        await using var db = await dataSource.OpenConnectionAsync();
        var id = await db.QuerySingleOrDefaultAsync<Guid?>("""
            insert into queues (name, prefix) values (@name, @prefix)
            on conflict (prefix) where deleted_at is null do nothing returning id
            """, new { name = request.Name.Trim(), prefix });
        return id is null ? Results.Conflict(new { code = "prefix_taken", error = "This prefix is already in use." })
            : Results.Created($"/api/queues/{id}", new { id });
    }

    public async Task<IResult> Delete(Guid id)
    {
        await using var db = await dataSource.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var queue = await db.QuerySingleOrDefaultAsync<Guid?>(
            "select id from queues where id = @id and deleted_at is null for update", new { id }, tx);
        if (queue is null) return Results.NotFound(new { code = "queue_not_found" });

        var hasTickets = await db.ExecuteScalarAsync<bool>(
            "select exists(select 1 from tickets where queue_id = @id)", new { id }, tx);
        if (hasTickets) return Results.Conflict(new { code = "queue_has_tickets" });

        await db.ExecuteAsync("update queues set deleted_at = statement_timestamp() where id = @id", new { id }, tx);
        await tx.CommitAsync();
        return Results.NoContent();
    }

    public async Task<IResult> Rename(Guid id, RenameQueueRequest request)
    {
        if (!Platform.IsValidName(request.Name)) return Results.BadRequest(new { code = "invalid_name", error = "The name must be between 2 and 80 characters." });
        await using var db = await dataSource.OpenConnectionAsync();
        var rowsAffected = await db.ExecuteAsync("update queues set name = @name where id = @id and deleted_at is null",
            new { id, name = request.Name.Trim() });
        return rowsAffected == 0 ? Results.NotFound() : Results.NoContent();
    }
}
