using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Auth;

namespace PlanningPoker.Api.Realtime;

/// <summary>
/// Knows which hub connections belong to which user, so that when someone is removed from the organization their
/// open rooms are told (<c>accessRevoked</c>) and closed at once instead of lingering until a reconnect. A
/// reconnect is refused anyway: every connect re-reads the user's membership state.
/// </summary>
internal sealed class UserConnections(IHubContext<RoomHub, IRoomClient> hub) : ISessionRevocationListener
{
    /// <summary>How long the message gets to leave before the connection is cut.</summary>
    internal static readonly TimeSpan FlushGrace = TimeSpan.FromMilliseconds(300);

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, HubCallerContext>> _byUser = new();

    public void Add(Guid userId, HubCallerContext connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _byUser.GetOrAdd(userId, _ => new()).TryAdd(connection.ConnectionId, connection);
    }

    public void Remove(Guid userId, string connectionId)
    {
        if (_byUser.TryGetValue(userId, out var connections))
        {
            connections.TryRemove(connectionId, out _);
            if (connections.IsEmpty)
            {
                _byUser.TryRemove(new KeyValuePair<Guid, ConcurrentDictionary<string, HubCallerContext>>(userId, connections));
            }
        }
    }

    public async ValueTask UserRevokedAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!_byUser.TryGetValue(userId, out var connections) || connections.IsEmpty)
        {
            return;
        }

        var open = connections.Values.ToList();
        foreach (var connection in open)
        {
            try
            {
                await hub.Clients.Client(connection.ConnectionId).AccessRevoked();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The connection may already be going away; it is closed below either way.
            }
        }

        await Task.Delay(FlushGrace, cancellationToken);
        foreach (var connection in open)
        {
            connection.Abort();
        }
    }
}
