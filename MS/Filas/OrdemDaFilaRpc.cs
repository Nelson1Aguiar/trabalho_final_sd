using Contratos.Filas;
using Dapper;
using Grpc.Core;
using Infraestrutura;
using Npgsql;

namespace Filas;

public sealed class OrdemDaFilaRpc(NpgsqlDataSource banco) : OrdemDaFila.OrdemDaFilaBase
{
    public override async Task<SenhaReservada> ChamarProxima(PedidoDeChamada pedido, ServerCallContext contexto)
    {
        if (!Guid.TryParse(pedido.FilaId, out var filaId) || !Guid.TryParse(pedido.OperacaoId, out var operacaoId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Identificador inválido."));

        await using var db = await banco.OpenConnectionAsync(contexto.CancellationToken);
        await using var tx = await db.BeginTransactionAsync();
        var existe = await db.QuerySingleOrDefaultAsync<Guid?>(
            "select id from filas where id = @filaId for update", new { filaId }, tx);
        if (existe is null) throw new RpcException(new Status(StatusCode.NotFound, "Fila inexistente."));

        var reserva = await db.QuerySingleOrDefaultAsync<Reserva>(
            "select senha_id from reservas where operacao_id = @operacaoId", new { operacaoId }, tx);
        if (reserva is not null)
        {
            var anterior = reserva.SenhaId.HasValue ? await db.QuerySingleAsync<Senha>(
                $"select {Senhas.Colunas} from senhas where id = @SenhaId", reserva, tx) : null;
            return Resposta(anterior);
        }

        var chamada = await db.QuerySingleOrDefaultAsync<Senha>($"""
            update senhas set chamada_em = clock_timestamp(), guiche = @guiche where id = (
                select id from senhas where fila_id = @filaId and chamada_em is null order by numero limit 1
            ) returning {Senhas.Colunas}
            """, new { filaId, pedido.Guiche }, tx);
        await db.ExecuteAsync("insert into reservas (operacao_id, fila_id, senha_id) values (@operacaoId, @filaId, @senhaId)",
            new { operacaoId, filaId, senhaId = chamada?.Id }, tx);
        if (chamada is not null)
        {
            var proxima = await db.QuerySingleOrDefaultAsync<Senha>($"""
                select {Senhas.Colunas} from senhas where fila_id = @filaId and chamada_em is null order by numero limit 1
                """, new { filaId }, tx);
            await Outbox.Guardar(db, tx, new(Guid.NewGuid(), "senha.chamada", filaId, chamada.ChamadaEm!.Value,
                chamada.Id, chamada.UsuarioId, chamada.Codigo, proxima?.UsuarioId, proxima?.Codigo, pedido.Guiche));
        }
        await tx.CommitAsync();
        return Resposta(chamada);
    }

    private record Reserva(Guid? SenhaId);

    private static SenhaReservada Resposta(Senha? senha) => senha is null ? new() : new()
    {
        Encontrada = true, SenhaId = senha.Id.ToString(), UsuarioId = senha.UsuarioId.ToString(), Codigo = senha.Codigo,
        EmitidaEmMs = new DateTimeOffset(senha.EmitidaEm).ToUnixTimeMilliseconds(),
        ChamadaEmMs = new DateTimeOffset(senha.ChamadaEm!.Value).ToUnixTimeMilliseconds()
    };
}
