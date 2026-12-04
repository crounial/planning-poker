using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlanningPoker.Domain.Users;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Auth;

/// <summary>
/// The 15-minute re-check (plan 2.2, layer 3). For each user with a session that may still be alive it asks GitHub
/// <c>GET /orgs/{org}/members/{login}</c> with the app's installation token. <c>204</c> confirms, <c>404</c>
/// revokes, and anything else (302, 403, rate limit, 5xx, no token) is "unknown": the user is kept, it is logged,
/// and the next tick tries again. Only the grace period (see <see cref="SessionService"/>) can end such a session.
/// </summary>
internal sealed partial class MembershipChecker(
    PlanningPokerDbContext db,
    InstallationTokenProvider installation,
    GitHubApiClient api,
    IEnumerable<ISessionRevocationListener> listeners,
    IOptions<GitHubOptions> options,
    TimeProvider clock,
    ILogger<MembershipChecker> logger)
{
    public async Task<MembershipCheckSummary> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow();
        var cutoff = now - settings.SessionLifetime;
        var users = await db.Users
            .Where(u => u.MembershipState == MembershipState.Active && u.LastLoginAt >= cutoff)
            .ToListAsync(cancellationToken);
        if (users.Count == 0)
        {
            return new MembershipCheckSummary(0, 0, 0, 0);
        }

        var confirmed = 0;
        var revoked = 0;
        var unknown = 0;
        var token = await installation.GetTokenAsync(cancellationToken);
        foreach (var user in users)
        {
            var result = token.IsOk
                ? await CheckAsync(token.Value!, settings.Organization, user.Login, cancellationToken)
                : new GitHubResult(token.Outcome);

            // The installation token may have been rejected: fetch a fresh one once and try this user again.
            if (result.Outcome == GitHubOutcome.Unauthorized && token.IsOk)
            {
                await installation.InvalidateAsync(token.Value!, cancellationToken);
                token = await installation.GetTokenAsync(cancellationToken);
                result = token.IsOk
                    ? await CheckAsync(token.Value!, settings.Organization, user.Login, cancellationToken)
                    : new GitHubResult(token.Outcome);
            }

            switch (result.Outcome)
            {
                case GitHubOutcome.Ok:
                    user.MembershipCheckedAt = clock.GetUtcNow();
                    confirmed++;
                    break;
                case GitHubOutcome.NotFound:
                    user.MembershipState = MembershipState.Revoked;
                    revoked++;
                    LogRevoked(logger, user.Login);
                    break;
                default:
                    unknown++;
                    LogUnknown(logger, user.Login, result.Outcome);
                    break;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        foreach (var user in users.Where(u => u.MembershipState == MembershipState.Revoked))
        {
            foreach (var listener in listeners)
            {
                await listener.UserRevokedAsync(user.Id, cancellationToken);
            }
        }

        return new MembershipCheckSummary(users.Count, confirmed, revoked, unknown);
    }

    private Task<GitHubResult> CheckAsync(string token, string organization, string login, CancellationToken cancellationToken) =>
        api.CheckOrgMemberAsync(token, organization, login, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Login} is no longer a member of the organization; the session is revoked")]
    private static partial void LogRevoked(ILogger logger, string login);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not re-confirm {Login} ({Outcome}); keeping the session for now")]
    private static partial void LogUnknown(ILogger logger, string login, GitHubOutcome outcome);
}

internal sealed record MembershipCheckSummary(int Checked, int Confirmed, int Revoked, int Unknown);

/// <summary>Runs <see cref="MembershipChecker"/> every <see cref="GitHubOptions.ReCheckInterval"/> while the app has a key.</summary>
internal sealed partial class MembershipRecheckService(
    IServiceScopeFactory scopes,
    IOptions<GitHubOptions> options,
    TimeProvider clock,
    ILogger<MembershipRecheckService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured || !settings.HasAppKey)
        {
            LogDisabled(logger);
            return;
        }

        using var timer = new PeriodicTimer(settings.ReCheckInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var checker = scope.ServiceProvider.GetRequiredService<MembershipChecker>();
            var summary = await checker.RunOnceAsync(stoppingToken);
            if (summary.Checked > 0)
            {
                LogRan(logger, summary.Checked, summary.Confirmed, summary.Revoked, summary.Unknown);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // One failed run (database or GitHub down) must not stop the loop.
            LogFailed(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Membership re-check is off: it needs GitHub:Organization, the client credentials and GitHub:PrivateKey. Sessions end after the session lifetime.")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Membership re-check: {Checked} checked, {Confirmed} confirmed, {Revoked} revoked, {Unknown} unknown")]
    private static partial void LogRan(ILogger logger, int @checked, int confirmed, int revoked, int unknown);

    [LoggerMessage(Level = LogLevel.Error, Message = "Membership re-check failed ({Error}); trying again at the next interval")]
    private static partial void LogFailed(ILogger logger, string error);
}
