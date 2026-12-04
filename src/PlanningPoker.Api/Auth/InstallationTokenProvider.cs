using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace PlanningPoker.Api.Auth;

/// <summary>
/// The app's own credential: signs a JSON Web Token with the private key, finds the organization's installation
/// once, and exchanges the JWT for an installation access token (valid one hour). The token lives in memory only
/// and is refreshed when under five minutes remain. Refreshing is single-flight: parallel callers share one
/// exchange. The installation must belong to the configured organization.
/// </summary>
internal sealed partial class InstallationTokenProvider(
    GitHubApiClient api,
    IOptions<GitHubOptions> options,
    TimeProvider clock,
    ILogger<InstallationTokenProvider> logger) : IDisposable
{
    private static readonly TimeSpan _refreshWindow = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private RSA? _key;
    private long? _installationId;
    private string? _token;
    private DateTimeOffset _expiresAt;

    /// <summary>True when a private key is configured, so the app can authenticate as itself.</summary>
    public bool IsAvailable => options.Value.HasAppKey;

    public void Dispose()
    {
        _gate.Dispose();
        _key?.Dispose();
    }

    public async Task<GitHubResult<string>> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (TryCached(out var cached))
        {
            return new GitHubResult<string>(GitHubOutcome.Ok, cached);
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Another caller may have refreshed while this one waited.
            if (TryCached(out cached))
            {
                return new GitHubResult<string>(GitHubOutcome.Ok, cached);
            }

            return await RefreshAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Forgets a token GitHub rejected (401), unless it has already been replaced.</summary>
    public async Task InvalidateAsync(string rejectedToken, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (string.Equals(_token, rejectedToken, StringComparison.Ordinal))
            {
                _token = null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool TryCached(out string token)
    {
        var current = Volatile.Read(ref _token);
        if (current is not null && clock.GetUtcNow() < _expiresAt - _refreshWindow)
        {
            token = current;
            return true;
        }

        token = string.Empty;
        return false;
    }

    private async Task<GitHubResult<string>> RefreshAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.HasAppKey || !settings.IsConfigured)
        {
            return new GitHubResult<string>(GitHubOutcome.Misconfigured);
        }

        try
        {
            _key ??= GitHubPrivateKey.Load(settings.PrivateKey);
        }
        catch (FormatException)
        {
            LogKeyUnreadable(logger);
            return new GitHubResult<string>(GitHubOutcome.Misconfigured);
        }

        var jwt = GitHubAppJwt.Create(settings.ClientId, _key, clock.GetUtcNow());

        if (_installationId is null)
        {
            var found = await api.GetOrgInstallationAsync(jwt, settings.Organization, cancellationToken);
            if (!found.IsOk)
            {
                LogInstallationLookupFailed(logger, found.Outcome);
                return new GitHubResult<string>(found.Outcome == GitHubOutcome.NotFound ? GitHubOutcome.Misconfigured : found.Outcome);
            }

            var installation = found.Value!;
            if (!string.Equals(installation.AccountLogin, settings.Organization, StringComparison.OrdinalIgnoreCase))
            {
                LogWrongAccount(logger);
                return new GitHubResult<string>(GitHubOutcome.Misconfigured);
            }

            LogInstallation(logger, installation.RepositorySelection);
            _installationId = installation.Id;
        }

        var created = await api.CreateInstallationTokenAsync(jwt, _installationId.Value, cancellationToken);
        if (!created.IsOk)
        {
            LogTokenFailed(logger, created.Outcome);
            return new GitHubResult<string>(created.Outcome);
        }

        _expiresAt = created.Value!.ExpiresAt;
        Volatile.Write(ref _token, created.Value.Token);
        return new GitHubResult<string>(GitHubOutcome.Ok, created.Value.Token);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "GitHub:PrivateKey could not be read; the app cannot authenticate as itself")]
    private static partial void LogKeyUnreadable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Looking up the app's installation on the organization failed ({Outcome}). Is the app installed on the organization?")]
    private static partial void LogInstallationLookupFailed(ILogger logger, GitHubOutcome outcome);

    [LoggerMessage(Level = LogLevel.Error, Message = "The app's installation belongs to a different account than GitHub:Organization")]
    private static partial void LogWrongAccount(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Found the organization's installation (repository selection: {RepositorySelection})")]
    private static partial void LogInstallation(ILogger logger, string repositorySelection);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Creating an installation access token failed ({Outcome})")]
    private static partial void LogTokenFailed(ILogger logger, GitHubOutcome outcome);
}
