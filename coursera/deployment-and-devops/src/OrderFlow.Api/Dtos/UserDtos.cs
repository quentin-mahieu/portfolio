using System.ComponentModel.DataAnnotations;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Dtos;

public record UserDto(int Id, string Username, UserRole Role, int? CustomerId, bool IsActive, DateTimeOffset CreatedAtUtc);

public class UserCreateRequest
{
    [Required]
    [StringLength(64, MinimumLength = 3)]
    [RegularExpression(@"^[a-z0-9._\-]{3,64}$", ErrorMessage = "Username must be lower-case letters, digits, dots, underscores or hyphens.")]
    public string Username { get; set; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 12)]
    public string Password { get; set; } = string.Empty;

    [Required]
    [EnumDataType(typeof(UserRole))]
    public UserRole Role { get; set; } = UserRole.Customer;

    /// <summary>Required when Role is Customer; ignored for staff accounts.</summary>
    public int? CustomerId { get; set; }
}
