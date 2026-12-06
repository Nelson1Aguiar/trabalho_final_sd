using System.Security.Claims;
using Contratos.Filas;
using Dapper;
using Grpc.Core;
using Infraestrutura;
using Npgsql;

namespace Atendimentos;

public record Pedido(Guid OperacaoId, Guid FilaId, Guid GuicheId);
public record Atendimento(Guid Id, Guid GuicheId, string Guiche, Guid FilaId, Guid AtendenteId, string Atendente,
    string Estado, Guid? SenhaId, Guid? ClienteId, string? Codigo, DateTime? ChamadaEm, DateTime? ConcluidoEm);

public sealed class Chamadas(NpgsqlDataSource banco, OrdemDaFila.OrdemDaFilaClient filas, ILogger<Chamadas> log)
{
    private const string Colunas = """
        id, guiche_id, guiche, fila_id, atendente_id, atendente, estado, senha_id, cliente_id, codigo, chamada_em, concluido_em
        """;

    public async Task<IResult> Chamar(Pedido pedido, ClaimsPrincipal usuario, CancellationToken ct)
    {
        if (pedido.OperacaoId == Guid.Empty || pedido.FilaId == Guid.Empty)
            return Results.BadRequest(new { erro = "Informe a fila e o identificador da operação." });
        await using var db = await banco.OpenConnectionAsync(ct);
        var atendenteId = usuario.UsuarioId();
        var guiche = await db.QuerySingleOrDefaultAsync<string>("select nome from guiches where id = @GuicheId", pedido);
        if (guiche is null) return Results.NotFound(new { erro = "Guichê inexistente." });

        await db.ExecuteAsync("""
            insert into atendimentos (id, guiche_id, guiche, fila_id, atendente_id, atendente, estado)
            values (@OperacaoId, @GuicheId, @guiche, @FilaId, @atendenteId, @nome, 'pendente')
            on conflict do nothing
            """, new { pedido.OperacaoId, pedido.GuicheId, pedido.FilaId, guiche, atendenteId, nome = usuario.Identity!.Name });
        var chamada = await Buscar(db, pedido.OperacaoId);
        if (chamada is null || chamada.AtendenteId != atendenteId || chamada.FilaId != pedido.FilaId ||
            chamada.GuicheId != pedido.GuicheId)
            return Results.Conflict(new { erro = "O guichê ou o atendente já possui uma chamada em andamento." });

        if (chamada.Estado == "pendente")
        {
            try
            {
                chamada = await Resolver(db, pedido.OperacaoId, ct);
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
            {
                log.LogWarning("Reserva {OperacaoId} aguardando o serviço de filas.", chamada.Id);
                return Results.Accepted("/api/atendimentos", chamada);
            }
        }
        return chamada.Estado switch
        {
            "vazia" => Results.Conflict(new { erro = "A fila está vazia." }),
            "invalida" => Results.NotFound(new { erro = "Fila inexistente." }),
            _ => Results.Ok(chamada)
        };
    }

    public async Task<Atendimento> Resolver(NpgsqlConnection db, Guid id, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        var chamada = await db.QuerySingleAsync<Atendimento>(
            $"select {Colunas} from atendimentos where id = @id for update", new { id }, tx);
        if (chamada.Estado != "pendente") return chamada;

        SenhaReservada senha;
        try
        {
            senha = await filas.ChamarProximaAsync(new PedidoDeChamada
            {
                OperacaoId = id.ToString(), FilaId = chamada.FilaId.ToString(), Guiche = chamada.Guiche
            }, deadline: DateTime.UtcNow.AddSeconds(4), cancellationToken: ct);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            await db.ExecuteAsync("update atendimentos set estado = 'invalida' where id = @id", new { id }, tx);
            await tx.CommitAsync(ct);
            return chamada with { Estado = "invalida" };
        }

        if (!senha.Encontrada)
        {
            await db.ExecuteAsync("update atendimentos set estado = 'vazia' where id = @id", new { id }, tx);
            await tx.CommitAsync(ct);
            return chamada with { Estado = "vazia" };
        }

        var senhaId = Guid.Parse(senha.SenhaId);
        var clienteId = Guid.Parse(senha.UsuarioId);
        var em = DateTimeOffset.FromUnixTimeMilliseconds(senha.ChamadaEmMs).UtcDateTime;
        var registro = await db.QuerySingleAsync<Atendimento>($"""
            update atendimentos set estado = 'aberto', senha_id = @senhaId, cliente_id = @clienteId,
                codigo = @codigo, chamada_em = @em where id = @id returning {Colunas}
            """, new { id, senhaId, clienteId, senha.Codigo, em }, tx);
        await Outbox.Guardar(db, tx, new(Guid.NewGuid(), "atendimento.iniciado", chamada.FilaId, em, senhaId,
            clienteId, senha.Codigo, Guiche: chamada.Guiche, AtendenteId: chamada.AtendenteId, Atendente: chamada.Atendente,
            EmitidaEm: DateTimeOffset.FromUnixTimeMilliseconds(senha.EmitidaEmMs).UtcDateTime));
        await tx.CommitAsync(ct);
        return registro;
    }

    public async Task<IResult> Concluir(Guid id, Guid atendenteId)
    {
        await using var db = await banco.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var atual = await db.QuerySingleOrDefaultAsync<Atendimento>(
            $"select {Colunas} from atendimentos where id = @id and atendente_id = @atendenteId for update",
            new { id, atendenteId }, tx);
        if (atual is null) return Results.NotFound();
        if (atual.Estado == "concluido") return Results.Ok(atual);
        if (atual.Estado != "aberto") return Results.Conflict(new { erro = "A chamada ainda não está aberta." });
        var registro = await db.QuerySingleAsync<Atendimento>($"""
            update atendimentos set estado = 'concluido', concluido_em = clock_timestamp()
            where id = @id returning {Colunas}
            """, new { id }, tx);
        await Outbox.Guardar(db, tx, new(Guid.NewGuid(), "atendimento.concluido", registro.FilaId,
            registro.ConcluidoEm!.Value, registro.SenhaId, registro.ClienteId, registro.Codigo,
            Guiche: registro.Guiche, AtendenteId: atendenteId, Atendente: registro.Atendente));
        await tx.CommitAsync();
        return Results.Ok(registro);
    }

    public async Task<IEnumerable<Atendimento>> Historico(ClaimsPrincipal usuario)
    {
        await using var db = await banco.OpenConnectionAsync();
        return await db.QueryAsync<Atendimento>($"""
            select {Colunas} from atendimentos
            where (estado in ('aberto', 'concluido') or (estado = 'pendente' and atendente_id = @id))
                and (@equipe or cliente_id = @id)
            order by (atendente_id = @id and estado in ('aberto','pendente')) desc, criado_em desc limit 100
            """, new { id = usuario.UsuarioId(), equipe = usuario.IsInRole("gestor") || usuario.IsInRole("atendente") });
    }

    private static Task<Atendimento?> Buscar(NpgsqlConnection db, Guid id) =>
        db.QuerySingleOrDefaultAsync<Atendimento>($"select {Colunas} from atendimentos where id = @id", new { id });
}
