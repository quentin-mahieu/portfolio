using SafeVault.Web.Data;
using SafeVault.Web.Models;
using SafeVault.Web.Security;

namespace SafeVault.Web.Services;

public sealed record AuthResult(
    bool Succeeded,
    string? Error = null,
    User? User = null,
    string? Token = null,
    string? Role = null,
    int ExpiresInSeconds = 0);

/// <summary>
/// Registration and login (Activity 2). Responsibilities:
///  - validate and normalize user input,
///  - hash passwords with bcrypt before they touch the database,
///  - verify credentials in a way that does not reveal whether an account exists,
///  - issue a JWT carrying the user's role for stateless authorization.
/// </summary>
public sealed class AuthService
{
    private readonly UserRepository _users;
    private readonly PasswordHasher _hasher;
    private readonly JwtTokenService _tokens;
    private readonly string _dummyHash;

    public AuthService(UserRepository users, PasswordHasher hasher, JwtTokenService tokens)
    {
        _users = users;
        _hasher = hasher;
        _tokens = tokens;
        // A valid bcrypt hash of a random value: verified when the account does not
        // exist so that both branches spend the same bcrypt work.
        _dummyHash = hasher.Hash(Guid.NewGuid().ToString("N"));
    }

    public AuthResult Register(string? username, string? email, string? password)
    {
        if (!InputValidator.TryValidateUsername(username, out var cleanUsername))
            return new AuthResult(false, "Username must be 3-32 characters and contain only letters, digits, '.', '_' or '-'.");
        if (!InputValidator.TryValidateEmail(email, out var cleanEmail))
            return new AuthResult(false, "A valid email address is required.");
        if (!InputValidator.IsStrongPassword(password))
            return new AuthResult(false, "Password must be at least 12 characters and include upper case, lower case, a digit and a symbol.");

        if (_users.FindByUsername(cleanUsername) is not null)
            return new AuthResult(false, "Username is already taken.");
        if (_users.FindByEmail(cleanEmail) is not null)
            return new AuthResult(false, "Email is already registered.");

        // Self-registered accounts always get the least-privileged role. Admin
        // accounts can only be promoted by an existing administrator.
        var hash = _hasher.Hash(password!);
        var id = _users.Insert(cleanUsername, cleanEmail, hash, Roles.User);
        var user = _users.FindById(id);
        return user is null
            ? new AuthResult(false, "The account could not be created.")
            : new AuthResult(true, User: user);
    }

    public AuthResult Login(string? usernameOrEmail, string? password)
    {
        if (string.IsNullOrWhiteSpace(usernameOrEmail) || string.IsNullOrEmpty(password))
            return new AuthResult(false, "Invalid username or password.");

        var user = _users.FindByLogin(usernameOrEmail.Trim());
        var hashToCheck = user?.PasswordHash ?? _dummyHash;
        var passwordValid = _hasher.Verify(password, hashToCheck);

        if (user is null || !passwordValid)
            // Same generic message for unknown user and wrong password: no account enumeration.
            return new AuthResult(false, "Invalid username or password.");

        var token = _tokens.CreateToken(user.UserId, user.Username, user.Role);
        return new AuthResult(true, User: user, Token: token, Role: user.Role, ExpiresInSeconds: _tokens.ExpirySeconds);
    }
}
