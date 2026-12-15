using Nexus.Domain.Common;

namespace Nexus.Domain.Auditing;

/// <summary>Platform-level log; TenantId is optional, so it is not filtered by tenant.</summary>
public class AuditLog : Entity
{
    public Guid? TenantId { get; set; }
    public Guid ActorId { get; set; }
    public required string Action { get; set; }
    public string? Details { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Webhook event ids already handled, for at-least-once delivery.</summary>
public class ProcessedWebhookEvent
{
    public required string Provider { get; set; }
    public required string EventId { get; set; }
    public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.UtcNow;
}
