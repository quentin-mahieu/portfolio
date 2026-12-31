using System.ComponentModel.DataAnnotations;

namespace EventEase.Models;

/// <summary>
/// Form model for the event sign-up page. DataAnnotations attributes give
/// immediate, field-level feedback; IValidatableObject adds cross-field rules.
/// </summary>
public class RegistrationRequest : IValidatableObject
{
    public static readonly string[] TicketTypes = { "Standard", "Student", "Speaker" };

    [Required(ErrorMessage = "Enter your full name.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "The name must be between 2 and 100 characters.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address, for example name@example.com.")]
    [StringLength(200, ErrorMessage = "The email address cannot exceed 200 characters.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your organisation or write Independent.")]
    [StringLength(120, ErrorMessage = "The organisation cannot exceed 120 characters.")]
    public string Organisation { get; set; } = string.Empty;

    [Range(1, 10, ErrorMessage = "Choose between 1 and 10 seats.")]
    public int Seats { get; set; } = 1;

    [Required(ErrorMessage = "Choose a ticket type.")]
    public string TicketType { get; set; } = "Standard";

    [Range(typeof(bool), "true", "true", ErrorMessage = "Please accept the event code of conduct.")]
    public bool AcceptsCodeOfConduct { get; set; }

    public bool NeedsAccessibilitySupport { get; set; }

    [StringLength(300, ErrorMessage = "Keep the note under 300 characters.")]
    public string? Notes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NeedsAccessibilitySupport && string.IsNullOrWhiteSpace(Notes))
        {
            yield return new ValidationResult(
                "Describe the support you need in the note so the organisers can prepare it.",
                new[] { nameof(Notes) });
        }

        if (TicketType == "Student" && Seats > 5)
        {
            yield return new ValidationResult(
                "Student tickets are limited to 5 seats per registration.",
                new[] { nameof(Seats) });
        }
    }
}
