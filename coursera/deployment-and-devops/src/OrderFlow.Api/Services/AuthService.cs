using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OrderFlow.Api.Data;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;
using OrderFlow.Api.Options;
using OrderFlow.Api.Security;
using OrderFlow.Api.Telemetry;

namespace OrderFlow.Api.Services;

public interface IAuthService
{
    Task<TokenResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    Task<TokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default);

    Task LogoutAsync(string refreshToken, CancellationToken cancellationToken = default);
}

/// <summary>
/// Username/password authentication with short-lived JWT access tokens and rotating refresh tokens.
/// Passwords are verified with PBKDF2 (PasswordHasher), failed attempts trigger a lockout, and a
/// refresh token presented after rotation revokes its whole token family (reuse detection).
/// </summary>
public sealed class AuthService : IAuthService
{
    private const string InvalidCredentialsMessage = "Invalid username or password.";

    // Used only to spend the same PBKDF2 work when the username does not exist (timing equalisation).
    private static readonly User DummyUser = new() { Username = "timing-equaliser" };
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(DummyUser, "Timing-Equalisation-Only-1!");

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly JwtOptions _jwtOptions;
    private readonly SecurityOptions _securityOptions;
    private readonly OrderFlowMetrics _metrics;
    private readonly TimeProvider _time;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        AppDbContext db,
        IPasswordHasher<User> passwordHasher,
        ITokenService tokenService,
        IOptions<JwtOptions> jwtOptions,
        IOptions<SecurityOptions> securityOptions,
        OrderFlowMetrics metrics,
        TimeProvider time,
        ILogger<AuthService> logger)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _jwtOptions = jwtOptions.Value;
        _securityOptions = securityOptions.Value;
        _metrics = metrics;
        _time = time;
        _logger = logger;
    }

    public async Task<TokenResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var normalized = request.Username.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == normalized, cancellationToken).ConfigureAwait(false);

        if (user is null)
        {
            _passwordHasher.VerifyHashedPassword(DummyUser, DummyHash, request.Password);
            _metrics.LoginFailed();
            throw new UnauthorizedException(InvalidCredentialsMessage);
        }

        if (!user.IsActive)
        {
            _metrics.LoginFailed();
            throw new UnauthorizedException(InvalidCredentialsMessage);
        }

        if (user.LockoutEndUtc.HasValue && user.LockoutEndUtc.Value > now)
        {
            _metrics.LoginFailed();
            throw new UnauthorizedException("Too many failed attempts. The account is temporarily locked; try again later.");
        }

        var verification = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            user.AccessFailedCount++;
            if (user.AccessFailedCount >= _securityOptions.MaxFailedLogins)
            {
                user.LockoutEndUtc = now.AddMinutes(_securityOptions.LockoutMinutes);
                user.AccessFailedCount = 0;
                _logger.LogWarning("Account {Username} locked until {LockoutEndUtc} after repeated failed logins", user.Username, user.LockoutEndUtc);
            }

            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _metrics.LoginFailed();
            throw new UnauthorizedException(InvalidCredentialsMessage);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            // The hashing parameters changed since the password was stored: re-hash transparently.
            user.PasswordHash = _passwordHasher.HashPassword(user, request.Password);
        }

        user.AccessFailedCount = 0;
        user.LockoutEndUtc = null;

        var response = IssueTokens(user, Guid.NewGuid(), now);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("User {Username} signed in", user.Username);
        return response;
    }

    public async Task<TokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var hash = _tokenService.HashRefreshToken(refreshToken);
        var existing = await _db.RefreshTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            throw new UnauthorizedException("Invalid refresh token.");
        }

        if (existing.RevokedAtUtc is not null)
        {
            // A rotated token was presented again: either replay or theft. Revoke the whole family.
            var familyId = existing.FamilyId;
            await _db.RefreshTokens
                .Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAtUtc, now), cancellationToken)
                .ConfigureAwait(false);
            _logger.LogWarning("Refresh token reuse detected for user {UserId}; token family {FamilyId} revoked", existing.UserId, familyId);
            throw new UnauthorizedException("Refresh token reuse detected. The session has been revoked; sign in again.");
        }

        if (existing.ExpiresAtUtc <= now)
        {
            throw new UnauthorizedException("Refresh token has expired.");
        }

        if (!existing.User.IsActive)
        {
            throw new UnauthorizedException("Account is disabled.");
        }

        var issued = _tokenService.CreateRefreshToken(existing.FamilyId, now);
        issued.Entity.UserId = existing.UserId;
        _db.RefreshTokens.Add(issued.Entity);

        existing.RevokedAtUtc = now;
        existing.ReplacedByTokenHash = issued.Entity.TokenHash;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var accessToken = _tokenService.CreateAccessToken(existing.User, now);
        return new TokenResponse(accessToken, "Bearer", _jwtOptions.AccessTokenMinutes * 60, issued.RawToken, issued.Entity.ExpiresAtUtc);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var hash = _tokenService.HashRefreshToken(refreshToken);

        // Idempotent: revoking an unknown or already revoked token is a no-op (no account enumeration).
        await _db.RefreshTokens
            .Where(t => t.TokenHash == hash && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAtUtc, now), cancellationToken)
            .ConfigureAwait(false);
    }

    private TokenResponse IssueTokens(User user, Guid familyId, DateTimeOffset now)
    {
        var accessToken = _tokenService.CreateAccessToken(user, now);
        var issued = _tokenService.CreateRefreshToken(familyId, now);
        issued.Entity.UserId = user.Id;
        _db.RefreshTokens.Add(issued.Entity);
        return new TokenResponse(accessToken, "Bearer", _jwtOptions.AccessTokenMinutes * 60, issued.RawToken, issued.Entity.ExpiresAtUtc);
    }
}
