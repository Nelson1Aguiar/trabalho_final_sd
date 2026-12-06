using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Infraestrutura;

public sealed class Mensageria(IConfiguration config)
{
    public const string Eventos = "plataforma.eventos";
    public const string Avisos = "plataforma.avisos";
    public const string Notificacoes = "notificacoes";
    public const string Relatorios = "relatorios";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<IConnection> Conectar(CancellationToken ct) => new ConnectionFactory
    {
        HostName = config["RABBITMQ_HOST"] ?? "rabbitmq",
        Port = config.GetValue("RABBITMQ_PORT", 5672),
        UserName = config["RABBITMQ_USER"] ?? "plataforma",
        Password = config.Obrigatorio("RABBITMQ_PASSWORD"),
        AutomaticRecoveryEnabled = false
    }.CreateConnectionAsync(ct);

    public static async Task Preparar(IChannel canal, CancellationToken ct)
    {
        await canal.ExchangeDeclareAsync(Eventos, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await canal.ExchangeDeclareAsync(Avisos, ExchangeType.Fanout, durable: true, cancellationToken: ct);
        foreach (var fila in new[] { Notificacoes, Relatorios })
        {
            await canal.QueueDeclareAsync(fila, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
            await canal.QueueBindAsync(fila, Eventos, "#", cancellationToken: ct);
        }
    }

    public static Task<IChannel> CanalDePublicacao(IConnection conexao, CancellationToken ct) =>
        conexao.CreateChannelAsync(new CreateChannelOptions(true, true), ct);

    public static ValueTask Publicar<T>(IChannel canal, string exchange, string rota, T valor, CancellationToken ct) =>
        canal.BasicPublishAsync(exchange, rota, mandatory: exchange == Eventos,
            new BasicProperties { Persistent = true, ContentType = "application/json" },
            JsonSerializer.SerializeToUtf8Bytes(valor, Json), ct);
}

public abstract class TrabalhadorAmqp(Mensageria broker, ILogger log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var conexao = await broker.Conectar(ct);
                await using var canal = await Mensageria.CanalDePublicacao(conexao, ct);
                await Mensageria.Preparar(canal, ct);
                await Trabalhar(conexao, canal, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Conexão ou processamento interrompido. Nova tentativa em três segundos.");
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
        }
    }

    protected abstract Task Trabalhar(IConnection conexao, IChannel publicacao, CancellationToken ct);
}

public abstract class Consumidor(string fila, Mensageria broker, ILogger log) : TrabalhadorAmqp(broker, log)
{
    protected override async Task Trabalhar(IConnection conexao, IChannel publicacao, CancellationToken ct)
    {
        await using var canal = await conexao.CreateChannelAsync(cancellationToken: ct);
        await canal.BasicQosAsync(0, 16, false, ct);
        var encerrado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        canal.ChannelShutdownAsync += (_, _) => { encerrado.TrySetResult(); return Task.CompletedTask; };
        var consumidor = new AsyncEventingBasicConsumer(canal);
        consumidor.ReceivedAsync += async (_, entrega) =>
        {
            try
            {
                var evento = JsonSerializer.Deserialize<Evento>(entrega.Body.Span, Mensageria.Json)
                    ?? throw new JsonException("Evento vazio.");
                await Consumir(evento, publicacao, ct);
                await canal.BasicAckAsync(entrega.DeliveryTag, false, ct);
            }
            catch (Exception erro)
            {
                encerrado.TrySetException(erro);
            }
        };
        await canal.BasicConsumeAsync(fila, false, consumidor, ct);
        await encerrado.Task.WaitAsync(ct);
    }

    protected abstract Task Consumir(Evento evento, IChannel publicacao, CancellationToken ct);
}
