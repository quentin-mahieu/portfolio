namespace OrderFlow.Api.Models;

public class User
{
    public int Id { get; set; }

    public string Username { get; set; } = string.Empty;

    /// <summary>PBKDF2 hash produced by <c>PasswordHasher&lt;User&gt;</c>. The plain password is never stored.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    public UserRole Role { get; set; } = UserRole.Customer;

    /// <summary>Set for Customer accounts so an order can be checked against its owner.</summary>
    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public bool IsActive { get; set; } = true;

    public int AccessFailedCount { get; set; }

    public DateTimeOffset? LockoutEndUtc { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public List<RefreshToken> RefreshTokens { get; set; } = new();
}
