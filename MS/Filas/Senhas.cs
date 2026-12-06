using Dapper;
using Infraestrutura;
using Npgsql;

namespace Filas;

public record Senha(Guid Id, Guid FilaId, Guid UsuarioId, string Codigo, DateTime EmitidaEm,
    DateTime? ChamadaEm, string? Guiche);
public record Acompanhamento(Guid Id, Guid FilaId, string Fila, string Codigo, DateTime EmitidaEm,
    DateTime? ChamadaEm, string? Guiche, long? Posicao);
public record PessoaNaFila(string Codigo, string Nome, DateTime EmitidaEm);

public sealed class Senhas(NpgsqlDataSource banco)
{
    internal const string Colunas = "id, fila_id, usuario_id, codigo, emitida_em, chamada_em, guiche";

    public async Task<IResult> Emitir(Guid filaId, Guid usuarioId, string nome)
    {
        await using var db = await banco.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var prefixo = await db.QuerySingleOrDefaultAsync<string>("select prefixo from filas where id = @filaId for update",
            new { filaId }, tx);
        if (prefixo is null) return Results.NotFound();
        var existente = await db.QuerySingleOrDefaultAsync<Senha>($"""
            select {Colunas} from senhas where fila_id = @filaId and usuario_id = @usuarioId and chamada_em is null
            """, new { filaId, usuarioId }, tx);
        if (existente is not null) return Results.Ok(existente);

        var numero = await db.QuerySingleAsync<int>(
            "update filas set sequencia = sequencia + 1 where id = @filaId returning sequencia", new { filaId }, tx);
        var codigo = $"{prefixo}-{numero:D3}";
        var senha = await db.QuerySingleAsync<Senha>($"""
            insert into senhas (fila_id, usuario_id, nome_cliente, numero, codigo)
            values (@filaId, @usuarioId, @nome, @numero, @codigo) returning {Colunas}
            """, new { filaId, usuarioId, nome, numero, codigo }, tx);
        var primeira = await db.ExecuteScalarAsync<bool>("""
            select not exists (select 1 from senhas where fila_id = @filaId and chamada_em is null and numero < @numero)
            """, new { filaId, numero }, tx);
        await Outbox.Guardar(db, tx, new(Guid.NewGuid(), "senha.emitida", filaId, senha.EmitidaEm, senha.Id,
            usuarioId, codigo, primeira ? usuarioId : null, primeira ? codigo : null));
        await tx.CommitAsync();
        return Results.Created("/api/filas/minhas-senhas", senha);
    }

    public async Task<IEnumerable<Acompanhamento>> Minhas(Guid usuarioId)
    {
        await using var db = await banco.OpenConnectionAsync();
        return await db.QueryAsync<Acompanhamento>("""
            select s.id, s.fila_id, f.nome as fila, s.codigo, s.emitida_em, s.chamada_em, s.guiche,
                case when s.chamada_em is null then (select count(*) from senhas antes
                    where antes.fila_id = s.fila_id and antes.chamada_em is null and antes.numero <= s.numero)
                end as posicao
            from senhas s join filas f on f.id = s.fila_id where s.usuario_id = @usuarioId
            order by (s.chamada_em is null) desc, s.emitida_em desc limit 100
            """, new { usuarioId });
    }

    public async Task<IEnumerable<PessoaNaFila>> Espera(Guid filaId)
    {
        await using var db = await banco.OpenConnectionAsync();
        return await db.QueryAsync<PessoaNaFila>("""
            select codigo, nome_cliente as nome, emitida_em from senhas
            where fila_id = @filaId and chamada_em is null order by numero limit 100
            """, new { filaId });
    }
}
