using System.Security.Cryptography;
using System.Text;

namespace UserApi.Security;

/// <summary>
/// Hashes passwords with PBKDF2-HMAC-SHA256 (100,000 iterations, random 16-byte salt, 32-byte key).
/// Stored format: base64(salt).base64(hash). A fresh salt is generated for every password,
/// so two users with the same password end up with different hashes.
/// </summary>
public static class PasswordHasher
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 100_000;
    private static readonly HashAlgorithmName Algorithm = HashAlgorithmName.SHA256;

    public static string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            Algorithm,
            KeySize);

        return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }
}
