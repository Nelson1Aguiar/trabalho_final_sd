using Dapper;
using Infraestrutura;
using Npgsql;
using RabbitMQ.Client;

namespace Relatorios;

public sealed class ProjetarEventos(NpgsqlDataSource banco, Mensageria broker, ILogger<ProjetarEventos> log)
    : Consumidor(Mensageria.Relatorios, broker, log)
{
    protected override async Task Consumir(Evento evento, IChannel publicacao, CancellationToken ct)
    {
        if (evento.Tipo is not ("senha.emitida" or "atendimento.iniciado" or "atendimento.concluido")) return;
        await using var db = await banco.OpenConnectionAsync(ct);
        var espera = (evento.Em - evento.EmitidaEm)?.TotalSeconds;
        await db.ExecuteAsync("""
            insert into fatos (evento_id, tipo, fila_id, em, espera_segundos, atendente_id, atendente)
            values (@Id, @Tipo, @FilaId, @Em, @espera, @AtendenteId, @Atendente) on conflict (evento_id) do nothing
            """, new { evento.Id, evento.Tipo, evento.FilaId, evento.Em, espera, evento.AtendenteId, evento.Atendente });
    }
}

public record Totais(long Emitidas, long Chamadas, long Concluidas, double? EsperaMediaSegundos);
public record Producao(Guid AtendenteId, string Atendente, long Concluidas);

public sealed class Indicadores(NpgsqlDataSource banco)
{
    public async Task<object> Consultar(Guid? filaId)
    {
        await using var db = await banco.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var totais = await db.QuerySingleAsync<Totais>("""
            select count(*) filter (where tipo = 'senha.emitida') as emitidas,
                count(*) filter (where tipo = 'atendimento.iniciado') as chamadas,
                count(*) filter (where tipo = 'atendimento.concluido') as concluidas,
                avg(espera_segundos) as espera_media_segundos
            from fatos where (cast(@filaId as uuid) is null or fila_id = @filaId)
            """, new { filaId }, tx);
        var equipe = await db.QueryAsync<Producao>("""
            select atendente_id, (array_agg(atendente order by em desc))[1] as atendente, count(*) as concluidas
            from fatos where tipo = 'atendimento.concluido' and (cast(@filaId as uuid) is null or fila_id = @filaId)
            group by atendente_id order by concluidas desc, atendente
            """, new { filaId }, tx);
        await tx.CommitAsync();
        return new { totais, equipe };
    }
}
