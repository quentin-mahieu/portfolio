using NUnit.Framework;
using SafeVault.Web.Security;

namespace SafeVault.Tests;

/// <summary>
/// Activity 3: cross-site scripting. Free text is sanitized before storage and
/// HTML-encoded whenever it is written into an HTML document.
/// </summary>
[TestFixture]
public class TestXssPrevention
{
    [TestCase("<script>alert('xss')</script>")]
    [TestCase("<SCRIPT SRC=//evil.example/xss.js></SCRIPT>")]
    [TestCase("<img src=x onerror=alert('xss')>")]
    [TestCase("<svg/onload=alert(1)>")]
    [TestCase("<iframe src=\"javascript:alert(1)\"></iframe>")]
    public void TestTagsAreRemovedBySanitization(string payload)
    {
        var sanitized = InputValidator.SanitizeFreeText(payload);
        Assert.That(sanitized, Does.Not.Contain("<"));
        Assert.That(sanitized, Does.Not.Contain(">"));
    }

    [Test]
    public void TestSanitizationKeepsPlainTextAroundTags()
    {
        var sanitized = InputValidator.SanitizeFreeText("<b>Hello</b> <script>alert(1)</script>world");
        Assert.That(sanitized, Is.EqualTo("Hello alert(1)world"));
    }

    [Test]
    public void TestNestedPayloadCannotReassembleATag()
    {
        // A single naive pass would turn "<scr<script>ipt>" into "<script>".
        var sanitized = InputValidator.SanitizeFreeText("<scr<script>ipt>alert(1)</script>");
        Assert.That(sanitized, Does.Not.Contain("<script"));
        Assert.That(sanitized, Does.Not.Contain("<"));
    }

    [Test]
    public void TestOutputEncodingNeutralizesMarkup()
    {
        const string payload = "<script>alert(\"xss\")</script>";
        var encoded = InputValidator.EncodeForHtml(payload);

        Assert.That(encoded, Is.EqualTo("&lt;script&gt;alert(&quot;xss&quot;)&lt;/script&gt;"));
        Assert.That(encoded, Does.Not.Contain("<script"));
    }

    [Test]
    public void TestEncodingIsSafeEvenWithoutPriorSanitization()
    {
        var encoded = InputValidator.EncodeForHtml("<img src=x onerror=alert(1)>");
        Assert.That(encoded, Does.Not.Contain("<"));
        Assert.That(encoded, Does.Not.Contain(">"));
    }
}
