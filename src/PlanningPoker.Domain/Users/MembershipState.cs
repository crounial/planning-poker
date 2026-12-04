namespace PlanningPoker.Domain.Users;

public enum MembershipState
{
    /// <summary>Confirmed member of the configured organization.</summary>
    Active,

    /// <summary>Was a member, is not any more. Sessions are refused until the person signs in again as a member.</summary>
    Revoked,
}
