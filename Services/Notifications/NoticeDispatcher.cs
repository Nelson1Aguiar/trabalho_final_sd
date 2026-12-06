using Infrastructure;
using RabbitMQ.Client;

namespace Notifications;

public record Notice(Guid UserId, string Text);

public sealed class NoticeDispatcher(MessageBroker broker, ILogger<NoticeDispatcher> log)
    : Consumer(MessageBroker.Notifications, broker, log)
{
    protected override async Task HandleEvent(QueueEvent queueEvent, IChannel publisher, CancellationToken ct)
    {
        var notices = new List<Notice>();
        if (queueEvent.EventType == "ticket.called" && queueEvent.UserId is Guid calledUser)
            notices.Add(new(calledUser, $"Ticket {queueEvent.Code}, please go to {queueEvent.Counter}."));
        if (queueEvent.NextUserId is Guid nextUser)
            notices.Add(new(nextUser, $"Your ticket {queueEvent.NextCode} is next in line."));

        await MessageBroker.Publish(publisher, MessageBroker.Notices, "",
            new { queueEvent.Id, queueEvent.QueueId, queueEvent.OccurredAt, notices }, ct);
    }
}
