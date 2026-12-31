using EventEase.Models;

namespace EventEase.Services;

public record RegistrationResult(bool Success, Attendee? Attendee, string? Error)
{
    public static RegistrationResult Ok(Attendee attendee) => new(true, attendee, null);

    public static RegistrationResult Fail(string error) => new(false, null, error);
}

public interface IRegistrationService
{
    RegistrationResult Register(int eventId, RegistrationRequest request);

    IReadOnlyList<Attendee> GetByEvent(int eventId);

    Attendee? Find(int eventId, Guid attendeeId);

    /// <summary>Total seats already booked for an event.</summary>
    int CountSeats(int eventId);

    int RemainingSeats(EventItem item);

    /// <summary>Returns true when the attendee existed and was removed.</summary>
    bool Cancel(int eventId, Guid attendeeId);
}

/// <summary>
/// In-memory registration store. It enforces the business rules that a
/// client-side form cannot enforce alone: the event must exist and be
/// published, seats must remain, and one email address registers once per event.
/// </summary>
public class InMemoryRegistrationService : IRegistrationService
{
    private readonly object _gate = new();
    private readonly Dictionary<int, List<Attendee>> _byEvent = new();
    private readonly IEventService _events;

    public InMemoryRegistrationService(IEventService events)
    {
        _events = events;

        // Seed a few attendees for event 1 and 2 so the attendance board is not empty.
        Seed(1, "Alex Morgan", "alex.morgan@example.com", "Northwind Labs", 1, "Standard", seatsCheckIn: 0);
        Seed(1, "Priya Raman", "priya.raman@example.com", "Contoso", 2, "Standard", seatsCheckIn: 2);
        Seed(1, "Sam Okafor", "sam.okafor@example.com", "Independent", 1, "Student", seatsCheckIn: 0);
        Seed(2, "Lina Fischer", "lina.fischer@example.com", "Fabrikam", 1, "Standard", seatsCheckIn: 1);
        Seed(2, "Tom Becker", "tom.becker@example.com", "Independent", 3, "Standard", seatsCheckIn: 0);
        Seed(3, "Nora Haddad", "nora.haddad@example.com", "Wide World Importers", 1, "Speaker", seatsCheckIn: 0);
    }

    public RegistrationResult Register(int eventId, RegistrationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var item = _events.GetById(eventId);
        if (item is null)
        {
            return RegistrationResult.Fail($"Event #{eventId} does not exist.");
        }

        if (!item.IsPublished)
        {
            return RegistrationResult.Fail("This event is still a draft and is not open for registration.");
        }

        var email = request.Email.Trim().ToLowerInvariant();

        lock (_gate)
        {
            var list = GetOrCreateList(eventId);

            if (list.Any(a => a.Email.Equals(email, StringComparison.OrdinalIgnoreCase)))
            {
                return RegistrationResult.Fail("This email address is already registered for this event.");
            }

            var remaining = item.Capacity - list.Sum(a => a.Seats);
            if (request.Seats > remaining)
            {
                return RegistrationResult.Fail(remaining <= 0
                    ? "This event is full. Please choose another event."
                    : $"Only {remaining} seat(s) left for this event. Reduce the number of seats to continue.");
            }

            var attendee = new Attendee
            {
                EventId = eventId,
                Reference = GenerateReference(),
                FullName = request.FullName.Trim(),
                Email = email,
                Organisation = request.Organisation.Trim(),
                Seats = request.Seats,
                TicketType = request.TicketType,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                RegisteredAt = DateTime.UtcNow
            };

            list.Add(attendee);
            return RegistrationResult.Ok(Copy(attendee));
        }
    }

    public IReadOnlyList<Attendee> GetByEvent(int eventId)
    {
        lock (_gate)
        {
            return _byEvent.TryGetValue(eventId, out var list)
                ? list.OrderBy(a => a.RegisteredAt).Select(Copy).ToList()
                : new List<Attendee>();
        }
    }

    public Attendee? Find(int eventId, Guid attendeeId)
    {
        lock (_gate)
        {
            if (!_byEvent.TryGetValue(eventId, out var list))
            {
                return null;
            }

            var found = list.FirstOrDefault(a => a.Id == attendeeId);
            return found is null ? null : Copy(found);
        }
    }

    public int CountSeats(int eventId)
    {
        lock (_gate)
        {
            return _byEvent.TryGetValue(eventId, out var list) ? list.Sum(a => a.Seats) : 0;
        }
    }

    public int RemainingSeats(EventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Math.Max(0, item.Capacity - CountSeats(item.Id));
    }

    public bool Cancel(int eventId, Guid attendeeId)
    {
        lock (_gate)
        {
            if (!_byEvent.TryGetValue(eventId, out var list))
            {
                return false;
            }

            return list.RemoveAll(a => a.Id == attendeeId) > 0;
        }
    }

    /// <summary>
    /// Internal helper used by the attendance service to persist a check-in.
    /// Returns false when the attendee is unknown.
    /// </summary>
    internal bool SetCheckIn(int eventId, Guid attendeeId, bool isCheckedIn, DateTime? whenUtc)
    {
        lock (_gate)
        {
            if (!_byEvent.TryGetValue(eventId, out var list))
            {
                return false;
            }

            var attendee = list.FirstOrDefault(a => a.Id == attendeeId);
            if (attendee is null)
            {
                return false;
            }

            attendee.IsCheckedIn = isCheckedIn;
            attendee.CheckedInAt = isCheckedIn ? whenUtc : null;
            return true;
        }
    }

    private void Seed(int eventId, string name, string email, string organisation, int seats, string ticketType, int seatsCheckIn)
    {
        var attendee = new Attendee
        {
            EventId = eventId,
            Reference = GenerateReference(),
            FullName = name,
            Email = email,
            Organisation = organisation,
            Seats = seats,
            TicketType = ticketType,
            RegisteredAt = DateTime.UtcNow.AddDays(-(eventId + 2)),
            IsCheckedIn = seatsCheckIn > 0,
            CheckedInAt = seatsCheckIn > 0 ? DateTime.UtcNow.AddHours(-1) : null
        };

        GetOrCreateList(eventId).Add(attendee);
    }

    private List<Attendee> GetOrCreateList(int eventId)
    {
        if (!_byEvent.TryGetValue(eventId, out var list))
        {
            list = new List<Attendee>();
            _byEvent[eventId] = list;
        }

        return list;
    }

    private static string GenerateReference()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = new char[6];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[Random.Shared.Next(alphabet.Length)];
        }

        return "EE-" + new string(chars);
    }

    private static Attendee Copy(Attendee source) => new()
    {
        Id = source.Id,
        EventId = source.EventId,
        Reference = source.Reference,
        FullName = source.FullName,
        Email = source.Email,
        Organisation = source.Organisation,
        Seats = source.Seats,
        TicketType = source.TicketType,
        Notes = source.Notes,
        RegisteredAt = source.RegisteredAt,
        IsCheckedIn = source.IsCheckedIn,
        CheckedInAt = source.CheckedInAt
    };
}
