using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Infrastructure;

public sealed class MessageBroker(IConfiguration config)
{
    public const string Events = "platform.events";
    public const string Notices = "platform.notices";
    public const string Notifications = "notifications";
    public const string Reports = "reports";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<IConnection> Connect(CancellationToken ct) => new ConnectionFactory
    {
        HostName = config.RequiredValue("RabbitMQ:Host"),
        Port = config.GetRequiredSection("RabbitMQ:Port").Get<int>(),
        UserName = config.RequiredValue("RabbitMQ:Username"),
        Password = config.RequiredValue("RabbitMQ:Password"),
        AutomaticRecoveryEnabled = false
    }.CreateConnectionAsync(ct);

    public static async Task DeclareTopology(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(Events, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(Notices, ExchangeType.Fanout, durable: true, cancellationToken: ct);
        foreach (var queue in new[] { Notifications, Reports })
        {
            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
            await channel.QueueBindAsync(queue, Events, "#", cancellationToken: ct);
        }
    }

    public static Task<IChannel> CreatePublisherChannel(IConnection connection, CancellationToken ct) =>
        connection.CreateChannelAsync(new CreateChannelOptions(true, true), ct);

    public static ValueTask Publish<T>(IChannel channel, string exchange, string routingKey, T value, CancellationToken ct) =>
        channel.BasicPublishAsync(exchange, routingKey, mandatory: exchange == Events,
            new BasicProperties { Persistent = true, ContentType = "application/json" },
            JsonSerializer.SerializeToUtf8Bytes(value, Json), ct);
}

public abstract class BrokerWorker(MessageBroker broker, ILogger log) : BackgroundService
{
    protected ILogger Logger { get; } = log;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var connection = await broker.Connect(ct);
                await using var channel = await MessageBroker.CreatePublisherChannel(connection, ct);
                await MessageBroker.DeclareTopology(channel, ct);
                Logger.LogInformation("RabbitMQ channel ready");
                await ProcessMessages(connection, channel, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Logger.LogWarning(ex, "Message processing stopped. Retrying in three seconds.");
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
        }
    }

    protected abstract Task ProcessMessages(IConnection connection, IChannel publisher, CancellationToken ct);
}

public abstract class Consumer(string queue, MessageBroker broker, ILogger log) : BrokerWorker(broker, log)
{
    protected override async Task ProcessMessages(IConnection connection, IChannel publisher, CancellationToken ct)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.BasicQosAsync(0, 16, false, ct);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.ChannelShutdownAsync += (_, _) => { stopped.TrySetResult(); return Task.CompletedTask; };
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                var queueEvent = JsonSerializer.Deserialize<QueueEvent>(delivery.Body.Span, MessageBroker.Json)
                    ?? throw new JsonException("The event payload is empty.");
                await HandleEvent(queueEvent, publisher, ct);
                Logger.LogInformation("Processed event {EventId} for ticket {TicketId}", queueEvent.Id, queueEvent.TicketId);
                await channel.BasicAckAsync(delivery.DeliveryTag, false, ct);
            }
            catch (Exception error)
            {
                Logger.LogError(error, "Failed to process RabbitMQ delivery");
                stopped.TrySetException(error);
            }
        };
        await channel.BasicConsumeAsync(queue, false, consumer, ct);
        await stopped.Task.WaitAsync(ct);
    }

    protected abstract Task HandleEvent(QueueEvent queueEvent, IChannel publisher, CancellationToken ct);
}
