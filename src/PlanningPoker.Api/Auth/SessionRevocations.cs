namespace PlanningPoker.Api.Auth;

/// <summary>
/// Told when a user's membership ends. In this chunk nothing is listening yet: hub connections are still bound to
/// participant tokens, not to users. Chunk G2 binds participants to users and registers a listener that sends
/// <c>accessRevoked</c> to the user's connections and closes them.
/// </summary>
internal interface ISessionRevocationListener
{
    ValueTask UserRevokedAsync(Guid userId, CancellationToken cancellationToken);
}
