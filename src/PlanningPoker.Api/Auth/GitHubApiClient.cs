using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace PlanningPoker.Api.Auth;

internal enum GitHubOutcome
{
    /// <summary>A success status (200, 201 or 204).</summary>
    Ok,

    Unauthorized,

    /// <summary>403 that is not a rate limit (for example the organization blocks the app, or SAML needs a session).</summary>
    Forbidden,

    NotFound,

    /// <summary>A 3xx. The client never follows redirects; for the membership check a 302 means "cannot tell".</summary>
    Redirected,

    RateLimited,

    /// <summary>Network error, timeout, 5xx or an unreadable answer.</summary>
    Unavailable,

    /// <summary>The app is set up in a way that cannot work (for example installed on the wrong account).</summary>
    Misconfigured,

    /// <summary>304: the stored copy is still current (a conditional request, free of rate limit).</summary>
    NotModified,

    /// <summary>410: the issue was deleted.</summary>
    Gone,
}

internal sealed record GitHubResult(GitHubOutcome Outcome, int? Status = null)
{
    public bool IsOk => Outcome == GitHubOutcome.Ok;
}

internal sealed record GitHubResult<T>(GitHubOutcome Outcome, T? Value = default, int? Status = null)
{
    public bool IsOk => Outcome == GitHubOutcome.Ok && Value is not null;
}

internal sealed record GitHubUser(long Id, string Login, string? Name, string AvatarUrl);

/// <summary><c>GET /user/memberships/orgs/{org}</c>: <c>state</c> is active or pending; <c>role</c> admin, member or billing_manager.</summary>
internal sealed record OrgMembership(string State, string Role, string OrganizationLogin);

internal sealed record AppInstallation(long Id, string AccountLogin, string RepositorySelection);

internal sealed record InstallationToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// The only code that talks to the GitHub REST API. Every call sets <c>Accept</c>, <c>X-GitHub-Api-Version</c> and
/// <c>User-Agent</c>, never follows a redirect, never throws on an HTTP status (it returns an outcome), and never
/// logs a token, an <c>Authorization</c> header or a response body.
/// </summary>
internal sealed partial class GitHubApiClient(
    IHttpClientFactory httpClients,
    IOptions<GitHubOptions> options,
    ILogger<GitHubApiClient> logger,
    TimeProvider? clock = null)
{
    public const string HttpClientName = "github";

    private const string UserAgent = "planning-poker";

    public Task<GitHubResult<GitHubUser>> GetUserAsync(string userToken, CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Get,
            "user",
            new AuthenticationHeaderValue("Bearer", userToken),
            body: null,
            ReadUser,
            cancellationToken);

    public Task<GitHubResult<OrgMembership>> GetMyOrgMembershipAsync(
        string userToken,
        string organization,
        CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Get,
            $"user/memberships/orgs/{Uri.EscapeDataString(organization)}",
            new AuthenticationHeaderValue("Bearer", userToken),
            body: null,
            ReadMembership,
            cancellationToken);

    /// <summary><c>GET /orgs/{org}/members/{username}</c>: 204 member, 404 not a member, 302 cannot tell.</summary>
    public async Task<GitHubResult> CheckOrgMemberAsync(
        string installationToken,
        string organization,
        string login,
        CancellationToken cancellationToken)
    {
        var result = await SendAsync<object>(
            HttpMethod.Get,
            $"orgs/{Uri.EscapeDataString(organization)}/members/{Uri.EscapeDataString(login)}",
            new AuthenticationHeaderValue("Bearer", installationToken),
            body: null,
            _ => new object(),
            cancellationToken);
        return new GitHubResult(result.Outcome, result.Status);
    }

    public Task<GitHubResult<AppInstallation>> GetOrgInstallationAsync(
        string appJwt,
        string organization,
        CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Get,
            $"orgs/{Uri.EscapeDataString(organization)}/installation",
            new AuthenticationHeaderValue("Bearer", appJwt),
            body: null,
            ReadInstallation,
            cancellationToken);

    public Task<GitHubResult<InstallationToken>> CreateInstallationTokenAsync(
        string appJwt,
        long installationId,
        CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Post,
            string.Create(CultureInfo.InvariantCulture, $"app/installations/{installationId}/access_tokens"),
            new AuthenticationHeaderValue("Bearer", appJwt),
            body: null,
            ReadInstallationToken,
            cancellationToken);

    /// <summary>
    /// Best-effort <c>DELETE /applications/{client_id}/token</c> (Basic authentication with the client ID and
    /// secret; the token goes in the body). Failure is only logged: the token expires after 8 hours anyway.
    /// </summary>
    public async Task RevokeUserTokenAsync(string userToken, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.ClientId}:{settings.ClientSecret}"));
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["access_token"] = userToken });
        var result = await SendAsync<object>(
            HttpMethod.Delete,
            $"applications/{Uri.EscapeDataString(settings.ClientId)}/token",
            new AuthenticationHeaderValue("Basic", basic),
            body,
            _ => new object(),
            cancellationToken);
        if (!result.IsOk)
        {
            LogRevokeFailed(logger, result.Outcome);
        }
    }

    private async Task<GitHubResult<T>> SendAsync<T>(
        HttpMethod method,
        string relativePath,
        AuthenticationHeaderValue authorization,
        string? body,
        Func<JsonElement, T?> read,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, relativePath);
        request.Headers.Authorization = authorization;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", options.Value.ApiVersion);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(UserAgent, "1"));
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        try
        {
            using var client = httpClients.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            var status = (int)response.StatusCode;
            var outcome = Classify(response);
            if (outcome != GitHubOutcome.Ok)
            {
                LogCall(logger, method.Method, status, outcome);
                return new GitHubResult<T>(outcome, default, status);
            }

            if (status == (int)HttpStatusCode.NoContent)
            {
                return new GitHubResult<T>(GitHubOutcome.Ok, read(default), status);
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(json);
            var value = read(document.RootElement);
            return value is null
                ? new GitHubResult<T>(GitHubOutcome.Unavailable, default, status)
                : new GitHubResult<T>(GitHubOutcome.Ok, value, status);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException
            && !cancellationToken.IsCancellationRequested)
        {
            LogCallFailed(logger, method.Method, exception.GetType().Name);
            return new GitHubResult<T>(GitHubOutcome.Unavailable);
        }
    }

    private static GitHubOutcome Classify(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        if (status is >= 200 and < 300)
        {
            return GitHubOutcome.Ok;
        }

        if (status is >= 300 and < 400)
        {
            return GitHubOutcome.Redirected;
        }

        var limited = response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining)
            && remaining.FirstOrDefault() == "0";
        var retryAfter = response.Headers.Contains("retry-after");
        return status switch
        {
            401 => GitHubOutcome.Unauthorized,
            403 or 429 when limited || retryAfter || status == 429 => GitHubOutcome.RateLimited,
            403 => GitHubOutcome.Forbidden,
            404 => GitHubOutcome.NotFound,
            _ => GitHubOutcome.Unavailable,
        };
    }

    private static GitHubUser? ReadUser(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number
            || !root.TryGetProperty("login", out var login) || login.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return new GitHubUser(
            id.GetInt64(),
            login.GetString()!,
            StringOrNull(root, "name"),
            StringOrNull(root, "avatar_url") ?? string.Empty);
    }

    private static OrgMembership? ReadMembership(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var state = StringOrNull(root, "state");
        var role = StringOrNull(root, "role");
        string? organization = null;
        if (root.TryGetProperty("organization", out var org) && org.ValueKind == JsonValueKind.Object)
        {
            organization = StringOrNull(org, "login");
        }

        return state is null || role is null || organization is null ? null : new OrgMembership(state, role, organization);
    }

    private static AppInstallation? ReadInstallation(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        string? account = null;
        if (root.TryGetProperty("account", out var accountElement) && accountElement.ValueKind == JsonValueKind.Object)
        {
            account = StringOrNull(accountElement, "login");
        }

        return account is null
            ? null
            : new AppInstallation(id.GetInt64(), account, StringOrNull(root, "repository_selection") ?? "unknown");
    }

    private static InstallationToken? ReadInstallationToken(JsonElement root)
    {
        var token = root.ValueKind == JsonValueKind.Object ? StringOrNull(root, "token") : null;
        var expires = root.ValueKind == JsonValueKind.Object ? StringOrNull(root, "expires_at") : null;
        return token is not null
            && DateTimeOffset.TryParse(expires, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiresAt)
            ? new InstallationToken(token, expiresAt)
            : null;
    }

    private static string? StringOrNull(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [LoggerMessage(Level = LogLevel.Information, Message = "GitHub {Method} answered {Status} ({Outcome})")]
    private static partial void LogCall(ILogger logger, string method, int status, GitHubOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub {Method} failed: {Error}")]
    private static partial void LogCallFailed(ILogger logger, string method, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Revoking the user token at GitHub did not succeed ({Outcome}); it expires on its own")]
    private static partial void LogRevokeFailed(ILogger logger, GitHubOutcome outcome);
}
