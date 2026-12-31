using EventEase.Models;

namespace EventEase.Services;

/// <summary>Snapshot of attendance for one event, recomputed from registrations.</summary>
public record AttendanceReport(
    int EventId,
    int Registrations,
    int RegisteredSeats,
    int CheckedInRegistrations,
    int CheckedInSeats)
{
    public double AttendanceRate => RegisteredSeats == 0
        ? 0
        : Math.Round(100.0 * CheckedInSeats / RegisteredSeats, 1);
}

public interface IAttendanceService
{
    bool CheckIn(int eventId, Guid attendeeId);

    bool UndoCheckIn(int eventId, Guid attendeeId);

    AttendanceReport GetReport(int eventId, int capacity);
}

/// <summary>
/// Tracks who actually showed up. Check-in state is stored on the attendee
/// record owned by the registration service, so every page (and every
/// reconnection) sees the same truth. Registered as a singleton.
/// </summary>
public class InMemoryAttendanceService : IAttendanceService
{
    private readonly InMemoryRegistrationService _registrations;

    public InMemoryAttendanceService(IRegistrationService registrations)
    {
        if (registrations is not InMemoryRegistrationService concrete)
        {
            throw new ArgumentException("The in-memory attendance service requires the in-memory registration store.", nameof(registrations));
        }

        _registrations = concrete;
    }

    public bool CheckIn(int eventId, Guid attendeeId)
    {
        var attendee = _registrations.Find(eventId, attendeeId);
        if (attendee is null)
        {
            return false;
        }

        // Checking in twice is a no-op that keeps the original timestamp.
        return attendee.IsCheckedIn || _registrations.SetCheckIn(eventId, attendeeId, true, DateTime.UtcNow);
    }

    public bool UndoCheckIn(int eventId, Guid attendeeId)
    {
        var attendee = _registrations.Find(eventId, attendeeId);
        if (attendee is null)
        {
            return false;
        }

        return !attendee.IsCheckedIn || _registrations.SetCheckIn(eventId, attendeeId, false, null);
    }

    public AttendanceReport GetReport(int eventId, int capacity)
    {
        var attendees = _registrations.GetByEvent(eventId);
        var checkedIn = attendees.Where(a => a.IsCheckedIn).ToList();

        // Never report more registered seats than the event capacity allows.
        var registeredSeats = Math.Min(capacity, attendees.Sum(a => a.Seats));
        var checkedInSeats = Math.Min(registeredSeats, checkedIn.Sum(a => a.Seats));

        return new AttendanceReport(
            eventId,
            attendees.Count,
            registeredSeats,
            checkedIn.Count,
            checkedInSeats);
    }
}
