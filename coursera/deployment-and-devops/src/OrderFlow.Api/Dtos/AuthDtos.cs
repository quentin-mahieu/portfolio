using System.ComponentModel.DataAnnotations;

namespace OrderFlow.Api.Dtos;

public class LoginRequest
{
    [Required]
    [StringLength(64, MinimumLength = 3)]
    public string Username { get; set; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public string Password { get; set; } = string.Empty;
}

public class RefreshRequest
{
    [Required]
    [StringLength(256, MinimumLength = 32)]
    public string RefreshToken { get; set; } = string.Empty;
}

public class LogoutRequest
{
    [Required]
    [StringLength(256, MinimumLength = 32)]
    public string RefreshToken { get; set; } = string.Empty;
}

public record TokenResponse(
    string AccessToken,
    string TokenType,
    int ExpiresInSeconds,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAtUtc);

public record MeResponse(int Id, string Username, string Role, int? CustomerId);
