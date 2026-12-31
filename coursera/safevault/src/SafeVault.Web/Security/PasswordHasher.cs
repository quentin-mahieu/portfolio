namespace SafeVault.Web.Security;

/// <summary>
/// Password hashing with bcrypt (work factor 12). bcrypt generates a random salt per
/// password and embeds it in the resulting hash, so two users with the same password
/// get different hashes and the stored value cannot be reversed.
/// </summary>
public sealed class PasswordHasher
{
    public const int WorkFactor = 12;

    public string Hash(string password)
    {
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("Password must not be empty.", nameof(password));
        return BCrypt.Net.BCrypt.HashPassword(password, WorkFactor);
    }

    /// <summary>Constant-time verification performed by the bcrypt library. Never throws on malformed hashes.</summary>
    public bool Verify(string password, string storedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(storedHash))
            return false;
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, storedHash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }
}
