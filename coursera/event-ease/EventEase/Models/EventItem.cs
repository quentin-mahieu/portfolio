using System.ComponentModel.DataAnnotations;

namespace EventEase.Models;

/// <summary>
/// An event shown as a card in EventEase. The same annotations drive the
/// Event Card edit form and the server-side checks in the services.
/// </summary>
public class EventItem
{
    public static readonly string[] Categories =
    {
        "Conference", "Workshop", "Networking", "Webinar", "Social", "General"
    };

    public int Id { get; set; }

    [Required(ErrorMessage = "A title is required.")]
    [StringLength(80, MinimumLength = 3, ErrorMessage = "The title must be between 3 and 80 characters.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "A short description is required.")]
    [StringLength(400, MinimumLength = 10, ErrorMessage = "The description must be between 10 and 400 characters.")]
    public string Description { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a category.")]
    [RegularExpression("^(Conference|Workshop|Networking|Webinar|Social|General)$",
        ErrorMessage = "Choose one of the listed categories.")]
    public string Category { get; set; } = "General";

    [Required(ErrorMessage = "A location is required.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "The location must be between 2 and 120 characters.")]
    public string Location { get; set; } = string.Empty;

    [Required(ErrorMessage = "A date and time are required.")]
    public DateTime StartsAt { get; set; } = DateTime.Today.AddDays(7).AddHours(18);

    [Range(1, 5000, ErrorMessage = "Capacity must be between 1 and 5000 seats.")]
    public int Capacity { get; set; } = 50;

    [Range(0, 100000, ErrorMessage = "The price cannot be negative or above 100000.")]
    public decimal Price { get; set; }

    public bool IsPublished { get; set; } = true;

    /// <summary>
    /// Creates an independent copy. The edit page works on a copy so that
    /// unsaved changes never leak into the shared in-memory catalogue.
    /// </summary>
    public EventItem Clone() => (EventItem)MemberwiseClone();

    public bool IsUpcoming => StartsAt >= DateTime.Now;
}
