using EventEase.Models;

namespace EventEase.Services;

public record SessionActivity(DateTime At, string Kind, string Description);

/// <summary>
/// Per-user session state. Registered as scoped, so under Interactive Server
/// one instance lives for the lifetime of the user's circuit: it survives
/// navigation between pages and is isolated from other users. It remembers
/// who registered during this session, which event they last opened and a
/// short activity trail that the /session page displays.
/// </summary>
public class UserSession
{
    private readonly List<SessionActivity> _activity = new();
    private int _pageViews;

    public Guid? AttendeeId { get; private set; }

    public string? DisplayName { get; private set; }

    public string? Email { get; private set; }

    public string? LastReference { get; private set; }

    public int? ActiveEventId { get; private set; }

    public string? ActiveEventTitle { get; private set; }

    public int PageViews => _pageViews;

    public IReadOnlyList<SessionActivity> Activity => _activity;

    public bool IsSignedIn => AttendeeId is not null;

    public void TrackPageView(string page)
    {
        _pageViews++;
        Add("Page", page);
    }

    public void SignIn(Attendee attendee)
    {
        ArgumentNullException.ThrowIfNull(attendee);
        AttendeeId = attendee.Id;
        DisplayName = attendee.FullName;
        Email = attendee.Email;
        LastReference = attendee.Reference;
        ActiveEventId = attendee.EventId;
        Add("Registered", $"{attendee.Reference} for event #{attendee.EventId}");
    }

    public void SignOut()
    {
        AttendeeId = null;
        DisplayName = null;
        Email = null;
        LastReference = null;
        Add("Signed out", "Session identity cleared");
    }

    public void SetActiveEvent(EventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ActiveEventId = item.Id;
        ActiveEventTitle = item.Title;
        Add("Opened event", $"#{item.Id} {item.Title}");
    }

    private void Add(string kind, string description)
    {
        _activity.Add(new SessionActivity(DateTime.Now, kind, description));

        // Keep the trail bounded so the scoped object cannot grow forever.
        if (_activity.Count > 30)
        {
            _activity.RemoveAt(0);
        }
    }
}
