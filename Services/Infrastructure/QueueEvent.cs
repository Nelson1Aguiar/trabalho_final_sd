namespace Infrastructure;

public record QueueEvent(
    Guid Id, string EventType, Guid QueueId, DateTime OccurredAt,
    Guid? TicketId = null, Guid? UserId = null, string? Code = null,
    Guid? NextUserId = null, string? NextCode = null, string? Counter = null,
    Guid? AgentId = null, string? Agent = null, DateTime? IssuedAt = null);
