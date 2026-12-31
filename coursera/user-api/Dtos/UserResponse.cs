namespace UserApi.Dtos;

/// <summary>
/// Representation of a user returned by the API.
/// Deliberately has no password or password hash property.
/// </summary>
public class UserResponse
{
    public int Id { get; init; }

    public string FullName { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public DateTime CreatedAtUtc { get; init; }

    public DateTime UpdatedAtUtc { get; init; }
}
