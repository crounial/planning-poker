namespace PlanningPoker.Domain.Users;

/// <summary>
/// A person who signed in with GitHub. Keyed by GitHub's numeric account id (logins can be renamed). No token of
/// any kind is stored: the user's GitHub token exists only inside the sign-in callback.
/// </summary>
public class User
{
    public Guid Id { get; set; }

    /// <summary>GitHub's numeric account id. Unique.</summary>
    public long GitHubUserId { get; set; }

    /// <summary>The current GitHub login. Display and the periodic membership re-check only; refreshed at every sign-in.</summary>
    public string Login { get; set; } = string.Empty;

    /// <summary>The profile name when set, else null (then <see cref="Login"/> is shown).</summary>
    public string? Name { get; set; }

    public string AvatarUrl { get; set; } = string.Empty;

    public OrgRole OrgRole { get; set; }

    public MembershipState MembershipState { get; set; }

    /// <summary>When membership of the configured organization was last confirmed (sign-in or the periodic re-check).</summary>
    public DateTimeOffset MembershipCheckedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastLoginAt { get; set; }

    /// <summary>What to show for this person: the profile name, else the login.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Login : Name;
}
