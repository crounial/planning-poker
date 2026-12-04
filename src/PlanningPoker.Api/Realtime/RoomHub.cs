using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Rooms;

namespace PlanningPoker.Api.Realtime;

/// <summary>
/// <c>/hubs/room?room=CODE</c>. Only participants of that room may connect (see
/// <see cref="ParticipantTokenAuthentication"/>). Each room is one SignalR group. The server pushes events
/// (<see cref="IRoomClient"/>); clients do not call hub methods. State-changing commands stay on REST.
/// </summary>
[Authorize(AuthenticationSchemes = ParticipantTokenAuthentication.Scheme)]
internal sealed class RoomHub(RoomService rooms, PresenceService presence) : Hub<IRoomClient>
{
    public override async Task OnConnectedAsync()
    {
        var (roomId, participantId) = ParticipantTokenAuthentication.Identify(Context.User!);
        var aborted = Context.ConnectionAborted;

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
            await presence.DisconnectedAsync(roomId, participantId);
            throw;
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User is { } user && user.Identity?.IsAuthenticated == true)
        {
            var (roomId, participantId) = ParticipantTokenAuthentication.Identify(user);
            await presence.DisconnectedAsync(roomId, participantId);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
