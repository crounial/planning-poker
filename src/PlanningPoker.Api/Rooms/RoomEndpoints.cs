using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

internal static class RoomEndpoints
{
    public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/rooms").WithTags("Rooms");

        // Responses carry tokens or room state: never cache them.
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapPost("/", CreateRoomAsync)
            .WithName("CreateRoom")
            .WithSummary("Create a room and become its facilitator.")
            .WithDescription(
                "Returns the join code and the facilitator token once. The token is also set as an HTTP-only cookie.");

        group.MapPost("/{code}/join", JoinRoomAsync)
            .WithName("JoinRoom")
            .WithSummary("Join a room by code with a display name.")
            .WithDescription(
                "Returns a participant token once and sets it as an HTTP-only cookie. "
                + "Display names are unique within a room (case-insensitive).");

        group.MapGet("/{code}", GetRoomAsync)
            .WithName("GetRoom")
            .WithSummary("Current room snapshot for an authenticated participant.")
            .WithDescription(
                "Requires the participant token, sent as the room's cookie or as 'Authorization: Bearer'.");

        return app;
    }

    private static async Task<Results<
        Created<ParticipantSessionResponse>,
        ValidationProblem>> CreateRoomAsync(
        CreateRoomRequest? request,
        RoomService rooms,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!RoomRequestValidation.TryValidate(request, out var valid, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        var created = await rooms.CreateRoomAsync(valid!, cancellationToken);
        ParticipantAuth.IssueCookie(http.Response, created.Room.Code, created.Token);

        var body = ToSession(created.Room.Code, created.Facilitator, created.Token);
        return TypedResults.Created($"/api/rooms/{created.Room.Code}", body);
    }

    private static async Task<Results<
        Created<ParticipantSessionResponse>,
        ValidationProblem,
        ProblemHttpResult>> JoinRoomAsync(
        string code,
        JoinRoomRequest? request,
        RoomService rooms,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!RoomRequestValidation.TryValidate(request, out var valid, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        var outcome = await rooms.JoinAsync(code, valid!, cancellationToken);
        switch (outcome.Status)
        {
            case JoinStatus.Joined:
                var roomCode = JoinCode.Normalize(code);
                ParticipantAuth.IssueCookie(http.Response, roomCode, outcome.Token!);
                var joined = outcome.Participant!;
                await hub.Clients.Group(RoomGroups.Name(joined.RoomId)).ParticipantJoined(
                    new ParticipantInfo(joined.Id, joined.DisplayName, joined.Role, joined.IsConnected, joined.JoinedAt));
                return TypedResults.Created(
                    $"/api/rooms/{roomCode}",
                    ToSession(roomCode, outcome.Participant!, outcome.Token!));
            case JoinStatus.RoomNotFound:
                return RoomNotFound();
            case JoinStatus.InvalidPassphrase:
                return TypedResults.Problem(
                    title: "Passphrase required or incorrect",
                    detail: "This room needs its passphrase to join.",
                    statusCode: StatusCodes.Status403Forbidden);
            case JoinStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts new participants.",
                    statusCode: StatusCodes.Status409Conflict);
            case JoinStatus.DuplicateName:
                return TypedResults.Problem(
                    title: "Display name already in use",
                    detail: "Someone in this room already uses that name. Choose a different one.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled join status {outcome.Status}.");
        }
    }

    private static async Task<Results<Ok<RoomSnapshot>, ProblemHttpResult>> GetRoomAsync(
        string code,
        RoomService rooms,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var room = await rooms.FindRoomAsync(code, cancellationToken);
        if (room is null)
        {
            return RoomNotFound();
        }

        var token = ParticipantAuth.ReadToken(http.Request, room.Code);
        var participant = await rooms.AuthenticateAsync(room, token, cancellationToken);
        if (participant is null)
        {
            http.Response.Headers.WWWAuthenticate = "Bearer";
            return TypedResults.Problem(
                title: "Not a participant",
                detail: "Join the room first, or send the participant token you were given.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return TypedResults.Ok(await rooms.BuildSnapshotAsync(room, participant, cancellationToken));
    }

    private static ProblemHttpResult RoomNotFound() => TypedResults.Problem(
        title: "Room not found",
        detail: "No room has that code.",
        statusCode: StatusCodes.Status404NotFound);

    private static ParticipantSessionResponse ToSession(string code, Participant participant, string token) =>
        new(code, participant.Id, participant.DisplayName, participant.Role, token);
}
