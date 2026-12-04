using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlanningPoker.Domain.Users;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Auth;

internal sealed record SignInOutcome(User? User, DenialReason? Reason, string? Login)
{
    public bool Allowed => User is not null;
}

/// <summary>
/// What happens inside the OAuth callback, the only place the user's GitHub token exists: learn who they are,
/// check they are an active member of the configured organization (fail closed), record them, and revoke the
/// token at GitHub on the way out. Nothing about the token is stored or logged.
/// </summary>
internal sealed partial class GitHubSignInService(
    GitHubApiClient api,
    PlanningPokerDbContext db,
    IOptions<GitHubOptions> options,
    IEnumerable<ISessionRevocationListener> listeners,
    TimeProvider clock,
    ILogger<GitHubSignInService> logger)
{
    public async Task<SignInOutcome> SignInAsync(string accessToken, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(accessToken);

        var settings = options.Value;
        try
        {
            var profile = await api.GetUserAsync(accessToken, cancellationToken);
            if (!profile.IsOk)
            {
                LogUnavailable(logger, profile.Outcome);
                return new SignInOutcome(null, DenialReason.Unavailable, null);
            }

            var github = profile.Value!;
            var membership = await api.GetMyOrgMembershipAsync(accessToken, settings.Organization, cancellationToken);
            var decision = MembershipPolicy.Decide(membership, settings.Organization);
            if (!decision.Allowed)
            {
                // A known user who is definitely no longer affiliated stops being a member right away.
                if (decision.Reason is DenialReason.NotMember)
                {
                    await RevokeKnownUserAsync(github.Id, cancellationToken);
                }

                LogRefused(logger, github.Login, GitHubOAuthEvents.ReasonName(decision.Reason!.Value));
                return new SignInOutcome(null, decision.Reason, github.Login);
            }

            var user = await UpsertAsync(github, decision.Role, cancellationToken);
            LogSignedIn(logger, github.Login);
            return new SignInOutcome(user, null, github.Login);
        }
        finally
        {
            // Best effort and last: the token has done its job whatever the outcome.
            await api.RevokeUserTokenAsync(accessToken, cancellationToken);
        }
    }

    private async Task RevokeKnownUserAsync(long gitHubUserId, CancellationToken cancellationToken)
    {
        var known = await db.Users.SingleOrDefaultAsync(u => u.GitHubUserId == gitHubUserId, cancellationToken);
        if (known is { MembershipState: MembershipState.Active })
        {
            known.MembershipState = MembershipState.Revoked;
            await db.SaveChangesAsync(cancellationToken);
            foreach (var listener in listeners)
            {
                await listener.UserRevokedAsync(known.Id, cancellationToken);
            }
        }
    }

    private async Task<User> UpsertAsync(GitHubUser github, OrgRole role, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.GitHubUserId == github.Id, cancellationToken);
        if (user is null)
        {
            user = new User { Id = Guid.CreateVersion7(), GitHubUserId = github.Id, CreatedAt = now };
            db.Users.Add(user);
        }

        user.Login = github.Login;
        user.Name = Fit(github.Name, 255);
        user.AvatarUrl = Fit(github.AvatarUrl, 2048) ?? string.Empty;
        user.OrgRole = role;
        user.MembershipState = MembershipState.Active;
        user.MembershipCheckedAt = now;
        user.LastLoginAt = now;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueViolations.IsViolationOf(exception, UniqueViolations.UserGitHubIdIndex))
        {
            // Two first sign-ins of the same person raced; the other one won. Use its row.
            db.ChangeTracker.Clear();
            user = await db.Users.SingleAsync(u => u.GitHubUserId == github.Id, cancellationToken);
            user.Login = github.Login;
            user.Name = Fit(github.Name, 255);
            user.AvatarUrl = Fit(github.AvatarUrl, 2048) ?? string.Empty;
            user.OrgRole = role;
            user.MembershipState = MembershipState.Active;
            user.MembershipCheckedAt = now;
            user.LastLoginAt = now;
            await db.SaveChangesAsync(cancellationToken);
        }

        return user;
    }

    /// <summary>Keeps a value within its column (GitHub's own limits are lower; this only guards a surprise).</summary>
    private static string? Fit(string? value, int length) =>
        value is not null && value.Length > length ? value[..length] : value;

    // Security events: the public GitHub login only, never a token, a code or an address.
    [LoggerMessage(Level = LogLevel.Information, Message = "Signed in {Login}")]
    private static partial void LogSignedIn(ILogger logger, string login);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in refused for {Login}: {Reason}")]
    private static partial void LogRefused(ILogger logger, string login, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in failed: GitHub could not tell who this is ({Outcome})")]
    private static partial void LogUnavailable(ILogger logger, GitHubOutcome outcome);
}
