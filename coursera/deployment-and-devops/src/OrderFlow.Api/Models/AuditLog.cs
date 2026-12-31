namespace OrderFlow.Api.Models;

/// <summary>Append-only trail of business events (order status changes, stock adjustments, catalogue edits).</summary>
public class AuditLog
{
    public long Id { get; set; }

    public string EntityType { get; set; } = string.Empty;

    public string EntityId { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string PerformedBy { get; set; } = string.Empty;

    public string? Details { get; set; }

    public DateTimeOffset PerformedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
