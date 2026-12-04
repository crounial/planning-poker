using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PlanningPoker.Api.Auth;

/// <summary>
/// The JSON Web Token a GitHub App uses to authenticate as itself: RS256, claims <c>iat</c>, <c>exp</c> and
/// <c>iss</c>. GitHub's rules: <c>iat</c> 60 seconds in the past (clock drift), <c>exp</c> no more than 10 minutes
/// ahead, <c>iss</c> the app's client ID. Hand-written (about 20 lines) so no JWT package is needed.
/// </summary>
internal static class GitHubAppJwt
{
    /// <summary>Lifetime used for tokens; GitHub's maximum is 10 minutes, one minute of slack is kept.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(9);

    public static string Create(string clientId, RSA key, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(key);

        var header = """{"alg":"RS256","typ":"JWT"}""";
        var payload = string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"iat":{{now.AddSeconds(-60).ToUnixTimeSeconds()}},"exp":{{now.Add(Lifetime).ToUnixTimeSeconds()}},"iss":"{{EscapeJson(clientId)}}"}""");

        var signingInput = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(header))
            + "."
            + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload));
        var signature = key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}

/// <summary>Reads the app private key from configuration: PEM text, PEM with literal <c>\n</c>, or base64 of the PEM.</summary>
internal static class GitHubPrivateKey
{
    public static RSA Load(string configured)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configured);

        var text = configured.Trim().Replace("\\n", "\n", StringComparison.Ordinal);
        if (!text.StartsWith("-----BEGIN", StringComparison.Ordinal))
        {
            try
            {
                text = Encoding.UTF8.GetString(Convert.FromBase64String(text));
            }
            catch (FormatException)
            {
                throw new FormatException("GitHub:PrivateKey is neither a PEM nor the base64 of a PEM.");
            }
        }

        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(text);
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            rsa.Dispose();

            // The message of the original exception is deliberately dropped: it must never echo key material.
            throw new FormatException("GitHub:PrivateKey could not be read as an RSA private key.");
        }

        return rsa;
    }
}
