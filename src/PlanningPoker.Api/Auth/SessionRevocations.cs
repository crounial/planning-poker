namespace PlanningPoker.Api.Auth;

/// <summary>
/// Told when a user's membership ends (by the periodic re-check or when a known user is refused at sign-in). The hub
/// registers one (<see cref="Realtime.UserConnections"/>) that sends <c>accessRevoked</c> to the user's open rooms and
/// closes those connections.
/// </summary>
internal interface ISessionRevocationListener
{
    ValueTask UserRevokedAsync(Guid userId, CancellationToken cancellationToken);
}
