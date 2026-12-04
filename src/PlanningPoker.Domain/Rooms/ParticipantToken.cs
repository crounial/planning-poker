using System.Security.Cryptography;
using System.Text;

namespace PlanningPoker.Domain.Rooms;

/// <summary>
/// Participant tokens are 256-bit random secrets handed to the participant once. Only the SHA-256 hash is
/// stored. A fast hash is appropriate because the token is high-entropy random data, not a password.
/// </summary>
public static class ParticipantToken
{
    private const int TokenBytes = 32;

    /// <summary>Length of the stored hash: lower-case hex of SHA-256.</summary>
    public const int HashLength = 64;

    public static (string Token, string Hash) Create()
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));
        return (token, Hash(token));
    }

    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
