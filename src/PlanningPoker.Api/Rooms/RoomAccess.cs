using Microsoft.AspNetCore.Http.HttpResults;
using PlanningPoker.Api.Auth;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Users;

namespace PlanningPoker.Api.Rooms;

/// <summary>
/// Works out who is calling (the signed-in user), which room the URL names, and which participant of it that user
/// is. Nothing else identifies anyone: there are no participant tokens.
/// </summary>
internal static class RoomAccess
{
    public const string SignInRequiredType = "urn:planning-poker:sign-in-required";
    public const string RoomArchivedType = "urn:planning-poker:room-archived";

    public static ProblemHttpResult RoomNotFound() => TypedResults.Problem(
        title: "Room not found",
        detail: "No room has that code.",
        statusCode: StatusCodes.Status404NotFound);

    public static ProblemHttpResult RoomArchived() => TypedResults.Problem(
        type: RoomArchivedType,
        title: "This room is archived",
        detail: "This room was created before sign-in with GitHub and is archived.",
        statusCode: StatusCodes.Status410Gone);

    /// <summary>The signed-in user, or the problem to answer with: 401 when signed out, 403 once removed from the organization.</summary>
    public static async Task<User?> TryGetUserAsync(
        HttpContext http,
        Action<ProblemHttpResult> fail,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(fail);

        var sessions = http.RequestServices.GetRequiredService<SessionService>();
        var session = await sessions.GetAsync(http, cancellationToken);
        switch (session.Status)
        {
            case SessionStatus.Active:
                return session.User;
            case SessionStatus.Revoked:
                fail(TypedResults.Problem(
                    type: AuthEndpoints.RevokedProblemType,
                    title: "No longer a member of the organization",
                    detail: "Only members of the organization can use this app.",
                    statusCode: StatusCodes.Status403Forbidden));
                return null;
            default:
                fail(TypedResults.Problem(
                    type: SignInRequiredType,
                    title: "Sign in with GitHub",
                    detail: session.Status == SessionStatus.Stale
                        ? "Your session ended. Sign in with GitHub again."
                        : "Sign in with GitHub first.",
                    statusCode: StatusCodes.Status401Unauthorized));
                return null;
        }
    }

    /// <summary>
    /// The room and the caller's participant, or the problem to answer with: 401 when signed out, 403 when removed
    /// from the organization or not in this room, 404 for an unknown code and 410 for an archived room.
    /// </summary>
    public static async Task<(Room Room, Participant Participant)?> TryAuthenticateAsync(
        string code,
        RoomService rooms,
        HttpContext http,
        Action<ProblemHttpResult> fail,
        CancellationToken cancellationToken)
    {
        var user = await TryGetUserAsync(http, fail, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var room = await rooms.FindRoomAsync(code, cancellationToken);
        if (room is null)
        {
            fail(RoomNotFound());
            return null;
        }

        if (room.IsArchived)
        {
            fail(RoomArchived());
            return null;
        }

        var participant = await rooms.FindParticipantAsync(room, user.Id, cancellationToken);
        if (participant is null)
        {
            fail(TypedResults.Problem(
                title: "Not a participant",
                detail: "Join the room first.",
                statusCode: StatusCodes.Status403Forbidden));
            return null;
        }

        return (room, participant);
    }
}
