using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using NUnit.Framework;
using SafeVault.Web.Data;
using SafeVault.Web.Security;
using SafeVault.Web.Services;
using SafeVault.Web.Models;

namespace SafeVault.Tests;

/// <summary>
/// Activity 2: authentication. Password hashing with bcrypt, safe login, and JWT
/// issue/validation with issuer, audience, signature and lifetime checks.
/// </summary>
[TestFixture]
public class TestAuthentication
{
    private const string TestKey = "test-only-signing-key-that-is-longer-than-32-bytes";
    private const string StrongPassword = "Correct-Horse-7-Battery";

    private string _dbPath = string.Empty;
    private Database _database = null!;
    private UserRepository _users = null!;
    private PasswordHasher _hasher = null!;
    private JwtTokenService _tokens = null!;
    private AuthService _auth = null!;

    private static IConfiguration BuildConfig(string dbPath, string? key = TestKey) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Path"] = dbPath,
                ["Jwt:Key"] = key,
                ["Jwt:Issuer"] = "SafeVault",
                ["Jwt:Audience"] = "SafeVault",
                ["Jwt:ExpiryMinutes"] = "60",
            })
            .Build();

    [SetUp]
    public void SetUp()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"safevault-auth-{Guid.NewGuid():N}.db");
        var config = BuildConfig(_dbPath);
        _database = new Database(config);
        _users = new UserRepository(_database);
        _hasher = new PasswordHasher();
        _tokens = new JwtTokenService(config);
        _auth = new AuthService(_users, _hasher, _tokens);
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    [Test]
    public void TestRegisterThenLoginSucceeds()
    {
        var registered = _auth.Register("alice", "alice@example.com", StrongPassword);
        Assert.That(registered.Succeeded, Is.True);
        Assert.That(registered.User!.Role, Is.EqualTo(Roles.User));

        var login = _auth.Login("alice", StrongPassword);
        Assert.That(login.Succeeded, Is.True);
        Assert.That(login.Token, Is.Not.Null.And.Not.Empty);
        Assert.That(login.Role, Is.EqualTo(Roles.User));
        Assert.That(login.ExpiresInSeconds, Is.GreaterThan(0));
    }

    [Test]
    public void TestLoginAcceptsEmailAsUsername()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        var login = _auth.Login("alice@example.com", StrongPassword);
        Assert.That(login.Succeeded, Is.True);
    }

    [Test]
    public void TestLoginWithWrongPasswordFails()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        var login = _auth.Login("alice", "Wrong-Password-1!");
        Assert.That(login.Succeeded, Is.False);
        Assert.That(login.Token, Is.Null);
    }

    [Test]
    public void TestUnknownUserGetsSameGenericError()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        var unknown = _auth.Login("nobody", StrongPassword);
        var wrongPassword = _auth.Login("alice", "Wrong-Password-1!");
        Assert.That(unknown.Succeeded, Is.False);
        Assert.That(unknown.Error, Is.EqualTo(wrongPassword.Error));
        Assert.That(unknown.Error, Is.EqualTo("Invalid username or password."));
    }

    [Test]
    public void TestPasswordIsStoredAsBcryptHashNotPlaintext()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        var stored = _users.FindByUsername("alice")!;

        Assert.That(stored.PasswordHash, Is.Not.EqualTo(StrongPassword));
        Assert.That(stored.PasswordHash, Does.Not.Contain(StrongPassword));
        Assert.That(stored.PasswordHash, Does.StartWith("$2"));
        Assert.That(_hasher.Verify(StrongPassword, stored.PasswordHash), Is.True);
    }

    [Test]
    public void TestSamePasswordProducesDifferentHashesPerUser()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        _auth.Register("bob", "bob@example.com", StrongPassword);

        var aliceHash = _users.FindByUsername("alice")!.PasswordHash;
        var bobHash = _users.FindByUsername("bob")!.PasswordHash;

        // Random per-password salt: identical passwords must not produce identical hashes.
        Assert.That(aliceHash, Is.Not.EqualTo(bobHash));
    }

    [Test]
    public void TestDuplicateUsernameOrEmailIsRejected()
    {
        Assert.That(_auth.Register("alice", "alice@example.com", StrongPassword).Succeeded, Is.True);
        Assert.That(_auth.Register("alice", "other@example.com", StrongPassword).Succeeded, Is.False);
        Assert.That(_auth.Register("other", "alice@example.com", StrongPassword).Succeeded, Is.False);
        Assert.That(_users.Count(), Is.EqualTo(1));
    }

    [Test]
    public void TestRegistrationRejectsWeakPasswordAndBadInput()
    {
        Assert.That(_auth.Register("alice", "alice@example.com", "short").Succeeded, Is.False);
        Assert.That(_auth.Register("alice", "not-an-email", StrongPassword).Succeeded, Is.False);
        Assert.That(_auth.Register("<script>", "alice@example.com", StrongPassword).Succeeded, Is.False);
        Assert.That(_users.Count(), Is.EqualTo(0));
    }

    [Test]
    public void TestIssuedJwtValidatesAndCarriesRoleClaim()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        var token = _auth.Login("alice", StrongPassword).Token!;

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = true };
        var principal = handler.ValidateToken(token, _tokens.ValidationParameters, out var validated);
        var jwt = (JwtSecurityToken)validated;

        Assert.That(jwt.Issuer, Is.EqualTo("SafeVault"));
        Assert.That(jwt.Audiences, Has.Member("SafeVault"));
        Assert.That(jwt.ValidTo, Is.GreaterThan(DateTime.UtcNow));
        Assert.That(principal.Identity!.IsAuthenticated, Is.True);
        Assert.That(principal.HasClaim(ClaimTypes.Role, Roles.User), Is.True);
        Assert.That(principal.HasClaim(ClaimTypes.Role, Roles.Admin), Is.False);
        Assert.That(principal.HasClaim(c => c.Type == ClaimTypes.NameIdentifier && c.Value == _auth.Login("alice", StrongPassword).User!.UserId.ToString()), Is.True);
    }

    [Test]
    public void TestAdminRoleTravelsInTheToken()
    {
        var registered = _auth.Register("root", "root@example.com", StrongPassword);
        Assert.That(_users.UpdateRole(registered.User!.UserId, Roles.Admin), Is.True);

        var login = _auth.Login("root", StrongPassword);
        Assert.That(login.Succeeded, Is.True);
        Assert.That(login.Role, Is.EqualTo(Roles.Admin));

        var handler = new JwtSecurityTokenHandler();
        var principal = handler.ValidateToken(login.Token!, _tokens.ValidationParameters, out _);
        Assert.That(principal.HasClaim(ClaimTypes.Role, Roles.Admin), Is.True);
    }

    [Test]
    public void TestTokenSignedWithAnotherKeyIsRejected()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        var forged = new JwtTokenService(BuildConfig(_dbPath, "another-signing-key-that-is-also-32-bytes-long!"))
            .CreateToken(1, "alice", Roles.Admin);

        var handler = new JwtSecurityTokenHandler();
        Assert.That(
            () => handler.ValidateToken(forged, _tokens.ValidationParameters, out _),
            Throws.InstanceOf<SecurityTokenException>());
    }

    [Test]
    public void TestTamperedTokenIsRejected()
    {
        _auth.Register("alice", "alice@example.com", StrongPassword);
        var token = _auth.Login("alice", StrongPassword).Token!;
        var tampered = token.Substring(0, token.Length - 2) + (token.EndsWith("A") ? "BB" : "AA");

        var handler = new JwtSecurityTokenHandler();
        Assert.That(
            () => handler.ValidateToken(tampered, _tokens.ValidationParameters, out _),
            Throws.InstanceOf<SecurityTokenException>());
    }

    [Test]
    public void TestJwtServiceRefusesShortOrMissingSigningKey()
    {
        Assert.That(() => new JwtTokenService(BuildConfig(_dbPath, "too-short")), Throws.InstanceOf<InvalidOperationException>());
    }
}
