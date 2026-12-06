using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;

namespace Infraestrutura;

public static class Outbox
{
    public const string Esquema = """
        create table if not exists eventos_pendentes (
            ordem bigint generated always as identity primary key,
            conteudo jsonb not null
        );
        """;

    public static Task Guardar(NpgsqlConnection db, NpgsqlTransaction tx, Evento evento) =>
        db.ExecuteAsync("insert into eventos_pendentes (conteudo) values (cast(@json as jsonb))",
            new { json = JsonSerializer.Serialize(evento, Mensageria.Json) }, tx);
}

public sealed class PublicadorOutbox(NpgsqlDataSource banco, Mensageria broker, ILogger<PublicadorOutbox> log)
    : TrabalhadorAmqp(broker, log)
{
    private sealed record Pendente(long Ordem, string Conteudo);

    protected override async Task Trabalhar(IConnection conexao, IChannel canal, CancellationToken ct)
    {
        while (conexao.IsOpen && !ct.IsCancellationRequested)
        {
            if (!await PublicarLote(canal, ct))
                await Task.Delay(TimeSpan.FromMilliseconds(350), ct);
        }
    }

    private async Task<bool> PublicarLote(IChannel canal, CancellationToken ct)
    {
        await using var db = await banco.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var lote = (await db.QueryAsync<Pendente>("""
            select ordem, conteudo::text from eventos_pendentes
            order by ordem limit 50 for update skip locked
            """, transaction: tx)).AsList();

        foreach (var item in lote)
        {
            var evento = JsonSerializer.Deserialize<Evento>(item.Conteudo, Mensageria.Json)!;
            await Mensageria.Publicar(canal, Mensageria.Eventos, evento.Tipo, evento, ct);
            await db.ExecuteAsync("delete from eventos_pendentes where ordem = @Ordem", item, tx);
        }
        await tx.CommitAsync(ct);
        return lote.Count > 0;
    }
}
