using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;

namespace SafeVault.Web.Security;

/// <summary>
/// Input validation and sanitization (Activity 1). Validation is allow-list based:
/// anything that is not explicitly valid is rejected instead of being "cleaned".
/// Output encoding (EncodeForHtml) is the primary XSS defense; SanitizeFreeText is
/// defense in depth applied before storage.
/// </summary>
public static partial class InputValidator
{
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 32;
    public const int MaxEmailLength = 254;
    public const int MaxTitleLength = 120;
    public const int MaxContentLength = 2000;
    public const int MinPasswordLength = 12;

    // Only letters, digits, dot, underscore and hyphen. Quotes, angle brackets,
    // semicolons and SQL keywords can never pass this allow-list.
    [GeneratedRegex(@"^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();

    public static bool TryValidateUsername(string? username, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(username))
            return false;

        var candidate = username.Trim();
        if (candidate.Length < MinUsernameLength || candidate.Length > MaxUsernameLength)
            return false;
        if (!UsernamePattern().IsMatch(candidate))
            return false;

        normalized = candidate;
        return true;
    }

    public static bool TryValidateEmail(string? email, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(email))
            return false;

        var candidate = email.Trim();
        if (candidate.Length > MaxEmailLength || candidate.Any(char.IsWhiteSpace))
            return false;
        if (!MailAddress.TryCreate(candidate, out var parsed))
            return false;

        // MailAddress accepts "Display Name <a@b.example>" and similar forms.
        // Require the bare address to match the input exactly and contain a dotted domain.
        if (!string.Equals(parsed.Address, candidate, StringComparison.OrdinalIgnoreCase))
            return false;

        var at = candidate.LastIndexOf('@');
        if (at <= 0 || at == candidate.Length - 1)
            return false;
        return parsed.Host.Contains('.') && !parsed.Host.StartsWith('.') && !parsed.Host.EndsWith('.');
    }

    public static bool IsStrongPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength || password.Length > 128)
            return false;

        var hasUpper = false;
        var hasLower = false;
        var hasDigit = false;
        var hasSymbol = false;

        foreach (var ch in password)
        {
            if (char.IsControl(ch))
                return false;
            if (char.IsUpper(ch)) hasUpper = true;
            else if (char.IsLower(ch)) hasLower = true;
            else if (char.IsDigit(ch)) hasDigit = true;
            else hasSymbol = true;
        }

        return hasUpper && hasLower && hasDigit && hasSymbol;
    }

    /// <summary>
    /// Removes HTML tags, their content-free delimiters, and control characters from
    /// free text. Script blocks are stripped as tags; what remains is plain text that
    /// must still be HTML-encoded on output.
    /// </summary>
    public static string SanitizeFreeText(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var withoutTags = StripTags(input);
        var sb = new StringBuilder(withoutTags.Length);
        foreach (var ch in withoutTags)
        {
            if (char.IsControl(ch) && ch != '\n' && ch != '\r' && ch != '\t')
                continue;
            sb.Append(ch);
        }

        return sb.ToString().Trim();
    }

    private static string StripTags(string input)
    {
        // Repeat until stable so nested payloads such as "<scr<script>ipt>" cannot
        // reassemble a tag after a single pass.
        var current = input;
        while (true)
        {
            var next = StripOnePass(current);
            if (next == current)
                return current;
            current = next;
        }
    }

    private static string StripOnePass(string input)
    {
        var sb = new StringBuilder(input.Length);
        var insideTag = false;
        foreach (var ch in input)
        {
            if (ch == '<')
            {
                insideTag = true;
                continue;
            }

            if (ch == '>')
            {
                insideTag = false;
                continue;
            }

            if (!insideTag)
                sb.Append(ch);
        }

        return sb.ToString();
    }

    /// <summary>HTML-encodes a value before it is written into an HTML document (XSS defense).</summary>
    public static string EncodeForHtml(string? input) => System.Net.WebUtility.HtmlEncode(input ?? string.Empty);
}
