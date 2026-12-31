namespace UserApi.Models;

/// <summary>
/// Internal user entity stored by the repository.
/// It is never returned directly by the API: controllers return
/// <see cref="UserApi.Dtos.UserResponse"/>, so the password hash never leaves the server.
/// </summary>
public class User
{
    public int Id { get; set; }

    public string FullName { get; set; } = string.Empty;

    /// <summary>Normalized (trimmed, lower-case) e-mail address used as the unique login identifier.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>PBKDF2 hash of the password. The clear-text password is never stored.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
