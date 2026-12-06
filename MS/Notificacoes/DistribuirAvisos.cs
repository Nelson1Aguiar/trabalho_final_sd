using Infraestrutura;
using RabbitMQ.Client;

namespace Notificacoes;

public record Aviso(Guid UsuarioId, string Texto);

public sealed class DistribuirAvisos(Mensageria broker, ILogger<DistribuirAvisos> log)
    : Consumidor(Mensageria.Notificacoes, broker, log)
{
    protected override async Task Consumir(Evento evento, IChannel publicacao, CancellationToken ct)
    {
        var avisos = new List<Aviso>();
        if (evento.Tipo == "senha.chamada" && evento.UsuarioId is Guid chamado)
            avisos.Add(new(chamado, $"Senha {evento.Codigo}, dirija-se ao {evento.Guiche}."));
        if (evento.ProximoUsuarioId is Guid proximo)
            avisos.Add(new(proximo, $"Sua senha {evento.ProximoCodigo} é a próxima da fila."));

        await Mensageria.Publicar(publicacao, Mensageria.Avisos, "",
            new { evento.Id, evento.FilaId, evento.Em, avisos }, ct);
    }
}
