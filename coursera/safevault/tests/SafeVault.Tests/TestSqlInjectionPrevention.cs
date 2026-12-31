using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using SafeVault.Web.Data;
using SafeVault.Web.Security;
using SafeVault.Web.Services;

namespace SafeVault.Tests;

/// <summary>
/// Activity 3: SQL injection payloads are bound as parameters and therefore treated
/// as plain data by SQLite. Each test runs against a fresh temporary database.
/// </summary>
[TestFixture]
public class TestSqlInjectionPrevention
{
    private string _dbPath = string.Empty;
    private Database _database = null!;
    private UserRepository _users = null!;
    private VaultRepository _vault = null!;
    private AuthService _auth = null!;

    [SetUp]
    public void SetUp()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"safevault-sqli-{Guid.NewGuid():N}.db");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Path"] = _dbPath,
                ["Jwt:Key"] = "test-only-signing-key-that-is-longer-than-32-bytes",
                ["Jwt:Issuer"] = "SafeVault",
                ["Jwt:Audience"] = "SafeVault",
            })
            .Build();

        _database = new Database(config);
        _users = new UserRepository(_database);
        _vault = new VaultRepository(_database);
        var hasher = new PasswordHasher();
        var tokens = new JwtTokenService(config);
        _auth = new AuthService(_users, hasher, tokens);

        var alice = _auth.Register("alice", "alice@example.com", "Correct-Horse-7-Battery");
        Assert.That(alice.Succeeded, Is.True);
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    [TestCase("admin' OR '1'='1")]
    [TestCase("admin' --")]
    [TestCase("' OR 1=1 --")]
    [TestCase("'; DROP TABLE Users; --")]
    [TestCase("\" OR \"\"=\"")]
    public void TestUserLookupTreatsPayloadAsData(string payload)
    {
        Assert.That(_users.FindByUsername(payload), Is.Null);
        Assert.That(_users.FindByLogin(payload), Is.Null);
        Assert.That(_users.FindByEmail(payload), Is.Null);
    }

    [Test]
    public void TestDropTablePayloadIsStoredAsPlainTextNotExecuted()
    {
        // Bypass the validation layer on purpose: even when the payload reaches the
        // data layer, @username binds it as a literal value, so it is merely stored
        // as a (nonsensical but harmless) username and the Users table survives.
        const string payload = "bob'; DROP TABLE Users; --";
        _users.Insert(payload, "bob@example.com", "hash", Roles.User);

        Assert.That(_users.Count(), Is.EqualTo(2));
        var stored = _users.FindByUsername(payload);
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.Username, Is.EqualTo(payload));
    }

    [Test]
    public void TestLoginWithSqlInjectionPayloadFails()
    {
        var result = _auth.Login("alice' --", "anything-wrong-1!");
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Token, Is.Null);

        var bypass = _auth.Login("' OR '1'='1", "' OR '1'='1");
        Assert.That(bypass.Succeeded, Is.False);
    }

    [Test]
    public void TestRegistrationRejectsSqlInjectionPayloadInUsername()
    {
        var result = _auth.Register("alice'; DROP TABLE Users; --", "mallory@example.com", "Correct-Horse-7-Battery");
        Assert.That(result.Succeeded, Is.False);
        Assert.That(_users.Count(), Is.EqualTo(1));
    }

    [Test]
    public void TestVaultSearchEscapesLikeWildcardsAndBindsPayloads()
    {
        var alice = _users.FindByUsername("alice")!;
        _vault.Insert(alice.UserId, "Bank account", "IBAN and PIN");
        _vault.Insert(alice.UserId, "Email recovery", "Backup codes");

        // "%" and "_" are LIKE wildcards; escaped, they match literally (no record contains them).
        Assert.That(_vault.SearchForOwner(alice.UserId, "%").Count, Is.EqualTo(0));
        Assert.That(_vault.SearchForOwner(alice.UserId, "_").Count, Is.EqualTo(0));

        // A SQL payload in a search term is data, never syntax.
        Assert.That(_vault.SearchForOwner(alice.UserId, "x' OR '1'='1").Count, Is.EqualTo(0));
        Assert.That(_vault.SearchForOwner(alice.UserId, "Bank").Count, Is.EqualTo(1));
    }
}
