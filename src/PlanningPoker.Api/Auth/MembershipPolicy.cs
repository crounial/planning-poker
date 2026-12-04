using PlanningPoker.Domain.Users;

namespace PlanningPoker.Api.Auth;

/// <summary>Why a GitHub account was refused. The names are the <c>reason</c> shown on the access-denied page.</summary>
internal enum DenialReason
{
    NotMember,
    Pending,
    BillingManager,

    /// <summary>The organization blocks the app, or SAML single sign-on needs an active session.</summary>
    Blocked,

    /// <summary>GitHub could not be reached or answered something unusable. Never allowed: sign-in fails closed.</summary>
    Unavailable,
}

internal sealed record MembershipDecision(bool Allowed, DenialReason? Reason, OrgRole Role)
{
    public static MembershipDecision Allow(OrgRole role) => new(true, null, role);

    public static MembershipDecision Deny(DenialReason reason) => new(false, reason, OrgRole.Member);
}

/// <summary>
/// The sign-in decision table (plan 2.2), as a pure function of what <c>GET /user/memberships/orgs/{org}</c> returned.
/// Only an active <c>admin</c> or <c>member</c> of exactly the configured organization is allowed.
/// </summary>
internal static class MembershipPolicy
{
    public static MembershipDecision Decide(GitHubResult<OrgMembership> result, string configuredOrganization)
    {
        ArgumentNullException.ThrowIfNull(result);

        switch (result.Outcome)
        {
            case GitHubOutcome.Ok when result.Value is { } membership:
                return DecideFor(membership, configuredOrganization);
            case GitHubOutcome.NotFound:
                return MembershipDecision.Deny(DenialReason.NotMember);
            case GitHubOutcome.Forbidden:
                return MembershipDecision.Deny(DenialReason.Blocked);
            default:
                return MembershipDecision.Deny(DenialReason.Unavailable);
        }
    }

    private static MembershipDecision DecideFor(OrgMembership membership, string configuredOrganization)
    {
        // A different organization in the answer would mean the wrong thing was asked; never allow it.
        if (!string.Equals(membership.OrganizationLogin, configuredOrganization, StringComparison.OrdinalIgnoreCase))
        {
            return MembershipDecision.Deny(DenialReason.Unavailable);
        }

        if (string.Equals(membership.State, "pending", StringComparison.OrdinalIgnoreCase))
        {
            return MembershipDecision.Deny(DenialReason.Pending);
        }

        if (!string.Equals(membership.State, "active", StringComparison.OrdinalIgnoreCase))
        {
            return MembershipDecision.Deny(DenialReason.Unavailable);
        }

        return membership.Role.ToUpperInvariant() switch
        {
            "ADMIN" => MembershipDecision.Allow(OrgRole.Admin),
            "MEMBER" => MembershipDecision.Allow(OrgRole.Member),
            "BILLING_MANAGER" => MembershipDecision.Deny(DenialReason.BillingManager),
            _ => MembershipDecision.Deny(DenialReason.Unavailable),
        };
    }
}
