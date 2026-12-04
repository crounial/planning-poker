using System.Text.RegularExpressions;

namespace PlanningPoker.Api.Auth;

/// <summary>
/// The <c>GitHub</c> configuration section: which organization may use the app and the GitHub App's credentials.
/// Secrets (<see cref="ClientSecret"/>, <see cref="PrivateKey"/>) come from user secrets locally and from Key Vault
/// backed App Service settings in Azure; they are never committed. Nothing here has a default organization.
/// </summary>
internal sealed partial class GitHubOptions
{
    public const string SectionName = "GitHub";

    internal const string KeyVaultReferencePrefix = "@Microsoft.KeyVault(";

    /// <summary>The GitHub organization login (the <c>github.com/&lt;login&gt;</c> slug). Only its members may use the app.</summary>
    public string Organization { get; set; } = string.Empty;

    /// <summary>The GitHub App's client ID (also the <c>iss</c> of the app's JSON Web Token).</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>The GitHub App's client secret. Secret.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>The GitHub App's private key: the PEM text, or the base64 of the PEM. Secret.</summary>
    public string PrivateKey { get; set; } = string.Empty;

    public Uri AuthorizeEndpoint { get; set; } = new("https://github.com/login/oauth/authorize");

    public Uri TokenEndpoint { get; set; } = new("https://github.com/login/oauth/access_token");

    public Uri ApiBaseUrl { get; set; } = new("https://api.github.com");

    /// <summary>
    /// Production refuses endpoints other than github.com unless this is true. It exists for the fake GitHub used in
    /// automated tests and is never set in an appsettings file.
    /// </summary>
    public bool AllowCustomEndpoints { get; set; }

    /// <summary>The <c>X-GitHub-Api-Version</c> sent on every call (the value the current GitHub docs show).</summary>
    public string ApiVersion { get; set; } = "2026-03-10";

    /// <summary>How long a sign-in lasts. Absolute: the session never slides.</summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromHours(8);

    /// <summary>How often signed-in members are re-checked against the organization.</summary>
    public TimeSpan ReCheckInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>A member who cannot be re-confirmed for this long has to sign in again.</summary>
    public TimeSpan ReCheckGrace { get; set; } = TimeSpan.FromHours(2);

    /// <summary>True when sign-in can work: an organization and the app's client credentials are set.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Organization)
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>True when the app can authenticate as itself (installation token), which the re-check needs.</summary>
    public bool HasAppKey => !string.IsNullOrWhiteSpace(PrivateKey);

    /// <summary>The characters GitHub allows in an organization login: letters, digits and single hyphens, at most 39.</summary>
    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    internal static partial Regex OrganizationPattern();

    /// <summary>Everything wrong with these settings. Production refuses to start when there is anything.</summary>
    public IReadOnlyList<string> Problems(bool production)
    {
        var problems = new List<string>();
        CheckOrganization(problems, production);
        CheckSecret(problems, nameof(ClientId), ClientId, production);
        CheckSecret(problems, nameof(ClientSecret), ClientSecret, production);
        CheckSecret(problems, nameof(PrivateKey), PrivateKey, production);

        if (production && !AllowCustomEndpoints)
        {
            CheckEndpoint(problems, nameof(AuthorizeEndpoint), AuthorizeEndpoint, "https://github.com/login/oauth/authorize");
            CheckEndpoint(problems, nameof(TokenEndpoint), TokenEndpoint, "https://github.com/login/oauth/access_token");
            CheckEndpoint(problems, nameof(ApiBaseUrl), ApiBaseUrl, "https://api.github.com/");
        }

        if (ReCheckInterval <= TimeSpan.Zero || SessionLifetime <= TimeSpan.Zero || ReCheckGrace <= TimeSpan.Zero)
        {
            problems.Add("GitHub session and re-check durations must be positive.");
        }

        return problems;
    }

    private void CheckOrganization(List<string> problems, bool production)
    {
        if (string.IsNullOrWhiteSpace(Organization))
        {
            if (production)
            {
                problems.Add("GitHub:Organization is not set. Only members of that organization may use the app; there is no default.");
            }

            return;
        }

        if (Organization.StartsWith(KeyVaultReferencePrefix, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("GitHub:Organization is an unresolved Key Vault reference.");
        }
        else if (!OrganizationPattern().IsMatch(Organization))
        {
            problems.Add("GitHub:Organization is not a valid GitHub organization login.");
        }
    }

    private static void CheckSecret(List<string> problems, string name, string value, bool production)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (production)
            {
                problems.Add($"GitHub:{name} is not set.");
            }
        }
        else if (value.TrimStart().StartsWith(KeyVaultReferencePrefix, StringComparison.OrdinalIgnoreCase))
        {
            // App Service passes the literal reference text through when it cannot resolve it.
            problems.Add($"GitHub:{name} is an unresolved Key Vault reference; check the app's access to the vault.");
        }
    }

    private static void CheckEndpoint(List<string> problems, string name, Uri actual, string expected)
    {
        if (!string.Equals(actual.AbsoluteUri, new Uri(expected).AbsoluteUri, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"GitHub:{name} is not the real GitHub endpoint (custom endpoints are for tests only).");
        }
    }
}
