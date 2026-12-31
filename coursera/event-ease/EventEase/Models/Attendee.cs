namespace EventEase.Models;

/// <summary>
/// A confirmed registration for one event. Created by the registration
/// service from a validated <see cref="RegistrationRequest"/>.
/// </summary>
public class Attendee
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public int EventId { get; set; }

    /// <summary>Short human-readable reference shown on the confirmation screen.</summary>
    public string Reference { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Organisation { get; set; } = string.Empty;

    public int Seats { get; set; } = 1;

    public string TicketType { get; set; } = "Standard";

    public string? Notes { get; set; }

    public DateTime RegisteredAt { get; set; } = DateTime.UtcNow;

    public bool IsCheckedIn { get; set; }

    public DateTime? CheckedInAt { get; set; }
}
