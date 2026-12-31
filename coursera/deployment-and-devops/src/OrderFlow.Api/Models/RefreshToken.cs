namespace OrderFlow.Api.Models;

/// <summary>
/// One rotation step of a user session. Only the SHA-256 hash of the token is persisted,
/// so a database leak cannot be replayed as a valid refresh token.
/// </summary>
public class RefreshToken
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public User User { get; set; } = null!;

    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Groups every token issued from the same login, so reuse of a rotated token revokes the whole family.</summary>
    public Guid FamilyId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public DateTimeOffset? RevokedAtUtc { get; set; }

    public string? ReplacedByTokenHash { get; set; }

    public bool IsActive => RevokedAtUtc is null && ExpiresAtUtc > DateTimeOffset.UtcNow;
}
