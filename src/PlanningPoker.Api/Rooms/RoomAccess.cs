using Microsoft.AspNetCore.Http.HttpResults;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

/// <summary>Finds the room named in the URL and the participant the request's token belongs to.</summary>
internal static class RoomAccess
{
    public static ProblemHttpResult RoomNotFound() => TypedResults.Problem(
        title: "Room not found",
        detail: "No room has that code.",
        statusCode: StatusCodes.Status404NotFound);

    /// <summary>
    /// The room and its participant, or the problem to answer with: 404 for an unknown code, 401 for a missing or
    /// unknown token.
    /// </summary>
    public static async Task<(Room Room, Participant Participant)?> TryAuthenticateAsync(
        string code,
        RoomService rooms,
        HttpContext http,
        Action<ProblemHttpResult> fail,
        CancellationToken cancellationToken)
    {
        var room = await rooms.FindRoomAsync(code, cancellationToken);
        if (room is null)
        {
            fail(RoomNotFound());
            return null;
        }

        var token = ParticipantAuth.ReadToken(http.Request, room.Code);
        var participant = await rooms.AuthenticateAsync(room, token, cancellationToken);
        if (participant is null)
        {
            http.Response.Headers.WWWAuthenticate = "Bearer";
            fail(TypedResults.Problem(
                title: "Not a participant",
                detail: "Join the room first, or send the participant token you were given.",
                statusCode: StatusCodes.Status401Unauthorized));
            return null;
        }

        return (room, participant);
    }
}
