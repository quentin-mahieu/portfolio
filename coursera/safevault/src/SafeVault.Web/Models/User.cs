namespace SafeVault.Web.Models;

/// <summary>A registered SafeVault account. PasswordHash holds a bcrypt hash, never plaintext.</summary>
public sealed class User
{
    public int UserId { get; init; }
    public string Username { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string PasswordHash { get; init; } = string.Empty;
    public string Role { get; init; } = "User";
    public string CreatedAt { get; init; } = string.Empty;
}

/// <summary>A sensitive record owned by exactly one user (financial record, credential note, ...).</summary>
public sealed class VaultRecord
{
    public int RecordId { get; init; }
    public int OwnerId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public string CreatedAt { get; init; } = string.Empty;
}

// ----- Request payloads ----------------------------------------------------

public sealed class RegisterRequest
{
    public string? Username { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
}

public sealed class LoginRequest
{
    public string? Username { get; set; }
    public string? Password { get; set; }
}

public sealed class CreateVaultRecordRequest
{
    public string? Title { get; set; }
    public string? Content { get; set; }
}

public sealed class ChangeRoleRequest
{
    public string? Role { get; set; }
}
