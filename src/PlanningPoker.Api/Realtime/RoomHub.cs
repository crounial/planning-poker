using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Rooms;

namespace PlanningPoker.Api.Realtime;

/// <summary>
/// <c>/hubs/room?room=CODE</c>. Only participants of that room may connect (see
/// <see cref="RoomMemberAuthentication"/>: the GitHub sign-in session). Each room is one SignalR group. The server pushes events
/// (<see cref="IRoomClient"/>); clients do not call hub methods. State-changing commands stay on REST.
/// </summary>
[Authorize(AuthenticationSchemes = RoomMemberAuthentication.Scheme)]
internal sealed class RoomHub(RoomService rooms, PresenceService presence, UserConnections connections) : Hub<IRoomClient>
{
    public override async Task OnConnectedAsync()
    {
        var (roomId, participantId, userId) = RoomMemberAuthentication.Identify(Context.User!);
        var aborted = Context.ConnectionAborted;

        // Registered first so a revocation that lands while the snapshot is being built still reaches this connection.
        connections.Add(userId, Context);

        // Join the group first so no event is missed between building the snapshot and subscribing.
        await Groups.AddToGroupAsync(Context.ConnectionId, RoomGroups.Name(roomId), aborted);
        await presence.ConnectedAsync(roomId, participantId, aborted);

        try
        {
            var snapshot = await rooms.BuildSnapshotForAsync(participantId, aborted);
            if (snapshot is not null)
            {
                await Clients.Caller.Snapshot(snapshot);
            }
        }
        catch
        {
            // SignalR does not call OnDisconnectedAsync when OnConnectedAsync throws (for example when the tab is
            // closed while connecting), so undo the connection we just counted.
            connections.Remove(userId, Context.ConnectionId);
            await presence.DisconnectedAsync(roomId, participantId);
            throw;
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User is { } user && user.Identity?.IsAuthenticated == true)
        {
            var (roomId, participantId, userId) = RoomMemberAuthentication.Identify(user);
            connections.Remove(userId, Context.ConnectionId);
            await presence.DisconnectedAsync(roomId, participantId);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
