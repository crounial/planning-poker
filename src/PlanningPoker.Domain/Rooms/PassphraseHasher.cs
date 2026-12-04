using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PlanningPoker.Domain.Rooms;

/// <summary>
/// Hashes optional room passphrases with PBKDF2-HMAC-SHA256 and a per-room salt.
/// Stored format: <c>pbkdf2-sha256$iterations$salt(base64)$hash(base64)</c>.
/// </summary>
public static class PassphraseHasher
{
    private const string Prefix = "pbkdf2-sha256";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    // OWASP guidance for PBKDF2-HMAC-SHA256 (2023): 600,000 iterations.
    public const int DefaultIterations = 600_000;

    public static string Hash(string passphrase, int iterations = DefaultIterations)
    {
        ArgumentNullException.ThrowIfNull(passphrase);
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(passphrase, salt, iterations);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Prefix}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    public static bool Verify(string passphrase, string? stored)
    {
        ArgumentNullException.ThrowIfNull(passphrase);
        if (string.IsNullOrEmpty(stored))
        {
            return false;
        }

        var parts = stored.Split('$');
        if (parts.Length != 4
            || parts[0] != Prefix
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
            || iterations < 1)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            return CryptographicOperations.FixedTimeEquals(Derive(passphrase, salt, iterations), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string passphrase, byte[] salt, int iterations)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            HashBytes);
    }
}
