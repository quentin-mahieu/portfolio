using System.ComponentModel.DataAnnotations;

namespace UserApi.Dtos;

/// <summary>
/// Payload for PUT /api/users/{id}. PUT replaces the user's details.
/// The password is optional: when it is omitted (null), the current password is kept;
/// when it is provided, it must satisfy the same strength rules as on creation.
/// </summary>
public class UserUpdateRequest
{
    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(80, MinimumLength = 2, ErrorMessage = "Full name must be between 2 and 80 characters.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Email must be a valid e-mail address.")]
    [StringLength(254, ErrorMessage = "Email must not exceed 254 characters.")]
    public string Email { get; set; } = string.Empty;

    [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be between 8 and 100 characters.")]
    [RegularExpression(@"^(?=.*[A-Za-z])(?=.*\d).+$", ErrorMessage = "Password must contain at least one letter and one digit.")]
    public string? Password { get; set; }
}
