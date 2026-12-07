using Dapper;
using Infrastructure;
using Npgsql;

namespace Visits;

public record CreateCounterRequest(string Name);
public record Counter(Guid Id, string Name, string? Agent, string? Code, string? Status);

public sealed class Counters(NpgsqlDataSource dataSource)
{
    public async Task<IEnumerable<Counter>> List()
    {
        await using var db = await dataSource.OpenConnectionAsync();
        return await db.QueryAsync<Counter>("""
            select c.id, c.name, v.agent, v.code, v.status from counters c
            left join visits v on v.counter_id = c.id and v.status in ('pending', 'open') and v.deleted_at is null
            where c.deleted_at is null
            order by c.name
            """);
    }

    public async Task<IResult> Create(CreateCounterRequest request)
    {
        if (!Platform.IsValidName(request.Name)) return Results.BadRequest(new { code = "invalid_name", error = "The name must be between 2 and 80 characters." });
        await using var db = await dataSource.OpenConnectionAsync();
        var id = await db.QuerySingleOrDefaultAsync<Guid?>("""
            insert into counters (name) values (@name) on conflict do nothing returning id
            """, new { name = request.Name.Trim() });
        return id is null ? Results.Conflict(new { code = "counter_name_taken", error = "A counter with this name already exists." })
            : Results.Created("/api/visits/counters", new { id });
    }
}
