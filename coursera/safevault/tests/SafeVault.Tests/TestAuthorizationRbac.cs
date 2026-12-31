using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using SafeVault.Web.Controllers;
using SafeVault.Web.Data;
using SafeVault.Web.Security;

namespace SafeVault.Tests;

/// <summary>
/// Activity 2: authorization and role-based access control. Verifies the attributes
/// that protect controllers, the role decisions, and object-level scoping (IDOR).
/// </summary>
[TestFixture]
public class TestAuthorizationRbac
{
    [Test]
    public void TestAdminControllerRequiresAdminRole()
    {
        var attribute = typeof(AdminController).GetCustomAttribute<AuthorizeAttribute>(inherit: true);
        Assert.That(attribute, Is.Not.Null);
        Assert.That(attribute!.Roles, Is.EqualTo(Roles.Admin));
    }

    [Test]
    public void TestAdminEndpointsDoNotAllowAnonymous()
    {
        foreach (var method in typeof(AdminController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            Assert.That(method.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Null, $"{method.Name} must not allow anonymous access.");
        }
    }

    [Test]
    public void TestVaultControllerRequiresAuthenticatedUser()
    {
        var classAttribute = typeof(VaultController).GetCustomAttribute<AuthorizeAttribute>(inherit: true);
        Assert.That(classAttribute, Is.Not.Null);
        // No role restriction: any authenticated user may access their own vault.
        Assert.That(classAttribute!.Roles, Is.Null.Or.Empty);

        foreach (var method in typeof(VaultController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            Assert.That(method.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Null, $"{method.Name} must not allow anonymous access.");
        }
    }

    [Test]
    public void TestOnlyRegisterAndLoginAreAnonymous()
    {
        var anonymousActions = typeof(AuthController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
            .Select(m => m.Name)
            .OrderBy(n => n)
            .ToArray();

        Assert.That(anonymousActions, Is.EqualTo(new[] { "Login", "Register" }));
    }

    [TestCase("Admin", Roles.Admin, true)]
    [TestCase("Admin", Roles.User, false)]
    [TestCase("User", Roles.Admin, false)]
    [TestCase("User", Roles.User, true)]
    [TestCase("admin", Roles.Admin, false)]
    [TestCase("", Roles.User, false)]
    [TestCase(null, Roles.User, false)]
    [TestCase("SuperAdmin", Roles.Admin, false)]
    public void TestIsInRoleIsExactAndCaseSensitive(string? role, string required, bool expected)
    {
        Assert.That(Roles.IsInRole(role, required), Is.EqualTo(expected));
    }

    [Test]
    public void TestAdminDashboardIsRestrictedToAdmin()
    {
        Assert.That(Roles.CanAccessAdminDashboard(Roles.Admin), Is.True);
        Assert.That(Roles.CanAccessAdminDashboard(Roles.User), Is.False);
        Assert.That(Roles.CanAccessAdminDashboard(null), Is.False);
        Assert.That(Roles.CanAccessAdminDashboard(""), Is.False);
    }

    [Test]
    public void TestOnlyAdminCanChangeRoles()
    {
        Assert.That(Roles.CanChangeRoles(Roles.Admin), Is.True);
        Assert.That(Roles.CanChangeRoles(Roles.User), Is.False);
    }

    [Test]
    public void TestRecordReadIsOwnerScopedOrAdmin()
    {
        Assert.That(Roles.CanReadRecord(Roles.User, callerUserId: 2, recordOwnerId: 2), Is.True);
        Assert.That(Roles.CanReadRecord(Roles.User, callerUserId: 2, recordOwnerId: 3), Is.False);
        Assert.That(Roles.CanReadRecord(Roles.Admin, callerUserId: 1, recordOwnerId: 3), Is.True);
        Assert.That(Roles.CanReadRecord(null, callerUserId: 2, recordOwnerId: 2), Is.False);
    }

    [Test]
    public void TestVaultQueriesAreScopedToOwnerInDatabase()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"safevault-rbac-{Guid.NewGuid():N}.db");
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Path"] = dbPath })
                .Build();
            var database = new Database(config);
            var users = new UserRepository(database);
            var vault = new VaultRepository(database);

            var aliceId = users.Insert("alice", "alice@example.com", "hash", Roles.User);
            var bobId = users.Insert("bob", "bob@example.com", "hash", Roles.User);
            var recordId = vault.Insert(aliceId, "Alice secret", "only for alice");

            // Bob cannot read Alice's record even with its exact id (IDOR protection).
            Assert.That(vault.FindForOwner(recordId, bobId), Is.Null);
            Assert.That(vault.ListForOwner(bobId), Is.Empty);
            Assert.That(vault.FindForOwner(recordId, aliceId), Is.Not.Null);
            Assert.That(vault.ListForOwner(aliceId).Count, Is.EqualTo(1));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
                File.Delete(dbPath);
        }
    }

    [Test]
    public void TestRoleUpdateOnlyAcceptsKnownRoles()
    {
        // AdminController.ChangeRole accepts only Roles.Admin or Roles.User; the
        // database CHECK constraint is the second line of defense.
        var allowed = Roles.All;
        Assert.That(allowed, Is.EquivalentTo(new[] { "Admin", "User" }));
    }
}
