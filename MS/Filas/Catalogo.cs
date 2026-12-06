using System.Text.RegularExpressions;
using Dapper;
using Infraestrutura;
using Npgsql;

namespace Filas;

public record DadosFila(string Nome, string Prefixo);
public record NomeFila(string Nome);
public record Fila(Guid Id, string Nome, string Prefixo, long Aguardando);

public sealed class Catalogo(NpgsqlDataSource banco)
{
    public async Task<IEnumerable<Fila>> Listar()
    {
        await using var db = await banco.OpenConnectionAsync();
        return await db.QueryAsync<Fila>("""
            select f.id, f.nome, f.prefixo, count(s.id) as aguardando from filas f
            left join senhas s on s.fila_id = f.id and s.chamada_em is null
            group by f.id order by f.nome
            """);
    }

    public async Task<IResult> Criar(DadosFila dados)
    {
        var prefixo = dados.Prefixo?.Trim().ToUpperInvariant() ?? "";
        if (!Plataforma.NomeValido(dados.Nome) || !Regex.IsMatch(prefixo, "^[A-Z]{1,5}$"))
            return Results.BadRequest(new { erro = "Use um nome e um prefixo de 1 a 5 letras." });
        await using var db = await banco.OpenConnectionAsync();
        var id = await db.QuerySingleOrDefaultAsync<Guid?>("""
            insert into filas (nome, prefixo) values (@nome, @prefixo)
            on conflict (prefixo) do nothing returning id
            """, new { nome = dados.Nome.Trim(), prefixo });
        return id is null ? Results.Conflict(new { erro = "Prefixo já utilizado." })
            : Results.Created($"/api/filas/{id}", new { id });
    }

    public async Task<IResult> Renomear(Guid id, NomeFila dados)
    {
        if (!Plataforma.NomeValido(dados.Nome)) return Results.BadRequest(new { erro = "Nome inválido." });
        await using var db = await banco.OpenConnectionAsync();
        var alteradas = await db.ExecuteAsync("update filas set nome = @nome where id = @id",
            new { id, nome = dados.Nome.Trim() });
        return alteradas == 0 ? Results.NotFound() : Results.NoContent();
    }
}
