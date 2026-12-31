using EventEase.Models;

namespace EventEase.Services;

public interface IEventService
{
    IReadOnlyList<EventItem> GetAll();

    EventItem? GetById(int id);

    EventItem Add(EventItem item);

    bool Update(EventItem item);

    bool Delete(int id);
}

/// <summary>
/// Thread-safe, in-memory event catalogue seeded with a few sample events.
/// Registered as a singleton so every user circuit sees the same data.
/// </summary>
public class InMemoryEventService : IEventService
{
    private readonly object _gate = new();
    private readonly List<EventItem> _events;
    private int _nextId;

    public InMemoryEventService()
    {
        var today = DateTime.Today;
        _events = new List<EventItem>
        {
            new()
            {
                Id = 1,
                Title = "Blazor Front-End Bootcamp",
                Description = "A hands-on day building interactive web apps with Razor components, routing and forms.",
                Category = "Workshop",
                Location = "Geneva Innovation Hub, Room A2",
                StartsAt = today.AddDays(12).AddHours(9),
                Capacity = 40,
                Price = 25m,
                IsPublished = true
            },
            new()
            {
                Id = 2,
                Title = "Cloud Native Meetup",
                Description = "Short talks on containers, CI/CD and running .NET services on modern cloud platforms.",
                Category = "Networking",
                Location = "Lausanne Digital Cafe",
                StartsAt = today.AddDays(19).AddHours(18).AddMinutes(30),
                Capacity = 80,
                Price = 0m,
                IsPublished = true
            },
            new()
            {
                Id = 3,
                Title = "Accessibility First Webinar",
                Description = "Practical techniques for keyboard navigation, screen readers and semantic markup.",
                Category = "Webinar",
                Location = "Online (link sent after registration)",
                StartsAt = today.AddDays(5).AddHours(14),
                Capacity = 500,
                Price = 0m,
                IsPublished = true
            },
            new()
            {
                Id = 4,
                Title = "API Design Clinic",
                Description = "Bring an endpoint and leave with a cleaner contract, better errors and useful tests.",
                Category = "Workshop",
                Location = "Nyon Co-working Space",
                StartsAt = today.AddDays(26).AddHours(13),
                Capacity = 24,
                Price = 40m,
                IsPublished = true
            },
            new()
            {
                Id = 5,
                Title = "Summer Developer Picnic",
                Description = "Informal evening for local developers, students and mentors. Food and games provided.",
                Category = "Social",
                Location = "Parc de la Grange, Geneva",
                StartsAt = today.AddDays(-6).AddHours(18),
                Capacity = 120,
                Price = 10m,
                IsPublished = true
            },
            new()
            {
                Id = 6,
                Title = "Annual Product Conference (draft)",
                Description = "Draft programme for the annual conference. Not published to attendees yet.",
                Category = "Conference",
                Location = "To be confirmed",
                StartsAt = today.AddDays(90).AddHours(9),
                Capacity = 600,
                Price = 120m,
                IsPublished = false
            }
        };
        _nextId = _events.Max(e => e.Id) + 1;
    }

    public IReadOnlyList<EventItem> GetAll()
    {
        lock (_gate)
        {
            // Return copies so callers cannot mutate the catalogue by accident.
            return _events.Select(e => e.Clone()).ToList();
        }
    }

    public EventItem? GetById(int id)
    {
        lock (_gate)
        {
            return _events.FirstOrDefault(e => e.Id == id)?.Clone();
        }
    }

    public EventItem Add(EventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (_gate)
        {
            var copy = item.Clone();
            copy.Id = _nextId++;
            _events.Add(copy);
            return copy.Clone();
        }
    }

    public bool Update(EventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (_gate)
        {
            var index = _events.FindIndex(e => e.Id == item.Id);
            if (index < 0)
            {
                return false;
            }

            _events[index] = item.Clone();
            return true;
        }
    }

    public bool Delete(int id)
    {
        lock (_gate)
        {
            return _events.RemoveAll(e => e.Id == id) > 0;
        }
    }
}
