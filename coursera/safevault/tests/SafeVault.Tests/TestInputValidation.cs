using NUnit.Framework;
using SafeVault.Web.Security;

namespace SafeVault.Tests;

/// <summary>
/// Activity 1: secure input validation. Mirrors and extends the baseline
/// Tests/TestInputValidation.cs (TestForSQLInjection, TestForXSS).
/// </summary>
[TestFixture]
public class TestInputValidation
{
    [TestCase("alice")]
    [TestCase("alice.smith")]
    [TestCase("alice_smith-01")]
    [TestCase("  alice  ")]
    public void TestValidUsernameIsAccepted(string username)
    {
        var accepted = InputValidator.TryValidateUsername(username, out var normalized);
        Assert.That(accepted, Is.True);
        Assert.That(normalized, Is.EqualTo(username.Trim()));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    [TestCase("ab")]
    [TestCase("alice smith")]
    [TestCase("alice@example.com")]
    [TestCase("alice;")]
    public void TestInvalidUsernameIsRejected(string? username)
    {
        Assert.That(InputValidator.TryValidateUsername(username, out _), Is.False);
    }

    [TestCase("admin' --")]
    [TestCase("admin' OR '1'='1")]
    [TestCase("' OR 1=1 --")]
    [TestCase("'; DROP TABLE Users; --")]
    [TestCase("1; DELETE FROM Users")]
    public void TestForSQLInjection(string payload)
    {
        // The username allow-list rejects quotes, spaces, semicolons and dashes
        // used by SQL payloads before the value ever reaches the data layer.
        Assert.That(InputValidator.TryValidateUsername(payload, out _), Is.False);
    }

    [Test]
    public void TestForXSS()
    {
        // Angle brackets and quotes are not allowed in usernames.
        Assert.That(InputValidator.TryValidateUsername("<script>alert('xss')</script>", out _), Is.False);
        Assert.That(InputValidator.TryValidateUsername("<img src=x onerror=alert(1)>", out _), Is.False);

        // Free text is stripped of tags before storage and HTML-encoded on output.
        var sanitized = InputValidator.SanitizeFreeText("<script>alert('xss')</script>Hello");
        Assert.That(sanitized, Does.Not.Contain("<"));
        Assert.That(sanitized, Does.Not.Contain(">"));
        Assert.That(sanitized, Does.Contain("Hello"));

        var encoded = InputValidator.EncodeForHtml("<script>alert(1)</script>");
        Assert.That(encoded, Is.EqualTo("&lt;script&gt;alert(1)&lt;/script&gt;"));
    }

    [Test]
    public void TestNestedTagPayloadIsNeutralizedToFixedPoint()
    {
        var sanitized = InputValidator.SanitizeFreeText("<scr<script>ipt>alert(1)</scr</script>ipt>");
        Assert.That(sanitized, Does.Not.Contain("<"));
        Assert.That(sanitized, Does.Not.Contain(">"));
    }

    [Test]
    public void TestSanitizeRemovesControlCharactersButKeepsNewlines()
    {
        var sanitized = InputValidator.SanitizeFreeText("line1\nline2\u0000\u0007");
        Assert.That(sanitized, Is.EqualTo("line1\nline2"));
    }

    [TestCase("user@example.com")]
    [TestCase("user.name+tag@sub.example.org")]
    public void TestValidEmailIsAccepted(string email)
    {
        Assert.That(InputValidator.TryValidateEmail(email, out _), Is.True);
    }

    [TestCase("")]
    [TestCase("plainaddress")]
    [TestCase("user@")]
    [TestCase("@example.com")]
    [TestCase("user@localhost")]
    [TestCase("user@example.com\r\nBcc: other@example.com")]
    [TestCase("Name <user@example.com>")]
    [TestCase("user@example.com; DROP TABLE Users")]
    [TestCase("<script>alert(1)</script>@example.com")]
    public void TestInvalidEmailIsRejected(string email)
    {
        Assert.That(InputValidator.TryValidateEmail(email, out _), Is.False);
    }

    [TestCase("Short1!aB")]
    [TestCase("allsymbols1!")]
    [TestCase("NoDigitsHere!!Aa")]
    [TestCase("nouppercase1!aa")]
    [TestCase("NOLOWERCASE1!AA")]
    [TestCase(null)]
    public void TestWeakPasswordIsRejected(string? password)
    {
        Assert.That(InputValidator.IsStrongPassword(password), Is.False);
    }

    [Test]
    public void TestStrongPasswordIsAccepted()
    {
        Assert.That(InputValidator.IsStrongPassword("Correct-Horse-7-Battery"), Is.True);
    }
}
