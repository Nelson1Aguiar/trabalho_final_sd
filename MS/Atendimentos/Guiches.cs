using Dapper;
using Infraestrutura;
using Npgsql;

namespace Atendimentos;

public record NomeGuiche(string Nome);
public record Guiche(Guid Id, string Nome, string? Atendente, string? Codigo, string? Estado);

public sealed class Guiches(NpgsqlDataSource banco)
{
    public async Task<IEnumerable<Guiche>> Listar()
    {
        await using var db = await banco.OpenConnectionAsync();
        return await db.QueryAsync<Guiche>("""
            select g.id, g.nome, a.atendente, a.codigo, a.estado from guiches g
            left join atendimentos a on a.guiche_id = g.id and a.estado in ('pendente', 'aberto')
            order by g.nome
            """);
    }

    public async Task<IResult> Criar(NomeGuiche dados)
    {
        if (!Plataforma.NomeValido(dados.Nome)) return Results.BadRequest(new { erro = "Nome inválido." });
        await using var db = await banco.OpenConnectionAsync();
        var id = await db.QuerySingleOrDefaultAsync<Guid?>("""
            insert into guiches (nome) values (@nome) on conflict do nothing returning id
            """, new { nome = dados.Nome.Trim() });
        return id is null ? Results.Conflict(new { erro = "Já existe um guichê com esse nome." })
            : Results.Created("/api/atendimentos/guiches", new { id });
    }
}
