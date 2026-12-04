using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlanningPoker.Domain.Users;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Auth;

internal enum SessionStatus
{
    /// <summary>No cookie, an expired or unreadable one, or a user that no longer exists.</summary>
    None,

    Active,

    /// <summary>The person was removed from the organization. Their session is refused.</summary>
    Revoked,

    /// <summary>Membership could not be re-confirmed for longer than the grace period: sign in again.</summary>
    Stale,
}

internal sealed record Session(SessionStatus Status, User? User);

/// <summary>
/// Reads the session cookie and then looks at the user's membership state in the database on every call, so a
/// revocation takes effect on the very next request (no cache to wait out).
/// </summary>
internal sealed class SessionService(
    PlanningPokerDbContext db,
    IOptions<GitHubOptions> options,
    TimeProvider clock)
{
    public async Task<Session> GetAsync(HttpContext http, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);

        var result = await http.AuthenticateAsync(AuthSetup.SessionScheme);
        var subject = result.Succeeded ? result.Principal.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        if (!Guid.TryParse(subject, CultureInfo.InvariantCulture, out var userId))
        {
            return new Session(SessionStatus.None, null);
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return new Session(SessionStatus.None, null);
        }

        if (user.MembershipState == MembershipState.Revoked)
        {
            return new Session(SessionStatus.Revoked, user);
        }

        // The grace rule only applies when the periodic re-check can actually run (it needs the app's private key).
        var settings = options.Value;
        if (settings.HasAppKey && clock.GetUtcNow() - user.MembershipCheckedAt > settings.ReCheckGrace)
        {
            return new Session(SessionStatus.Stale, user);
        }

        return new Session(SessionStatus.Active, user);
    }
}
