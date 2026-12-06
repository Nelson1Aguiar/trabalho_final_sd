using Dapper;
using Npgsql;

namespace Atendimentos;

public sealed class RecuperarChamadas(NpgsqlDataSource banco, Chamadas chamadas, ILogger<RecuperarChamadas> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var intervalo = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await intervalo.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var db = await banco.OpenConnectionAsync(ct);
                var ids = await db.QueryAsync<Guid>("""
                    select id from atendimentos where estado = 'pendente'
                    and criado_em < now() - interval '5 seconds' order by criado_em limit 20
                    """);
                foreach (var id in ids) await chamadas.Resolver(db, id, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Falha ao recuperar chamadas pendentes.");
            }
        }
    }
}
