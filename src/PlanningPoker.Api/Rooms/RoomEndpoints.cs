using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Hosting;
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
            .RequireRateLimiting(HostingSetup.CreateRoomPolicy)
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

        group.MapPut("/{code}/deck", ChangeDeckAsync)
            .WithName("ChangeDeck")
            .WithSummary("Change the room's card deck (facilitator only).")
            .WithDescription(
                "Refused while votes are in, or while a revealed result is showing (those cards have to stay valid). "
                + "Allowed before the first vote, or after a re-vote and before anyone votes again.");

        group.MapPost("/{code}/close", CloseRoomAsync)
            .WithName("CloseRoom")
            .WithSummary("Close the room (facilitator only).")
            .WithDescription(
                "No further votes or changes are accepted. History stays readable and the facilitator can still export.");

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
        PassphraseGuard guard,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!RoomRequestValidation.TryValidate(request, out var valid, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        var roomCode = JoinCode.Normalize(code);
        var client = ClientAddress.Of(http);
        if (guard.RetryAfter(roomCode, client) is { } wait)
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
            http.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return TypedResults.Problem(
                title: "Too many passphrase attempts",
                detail: $"Too many wrong passphrases for this room. Try again in {seconds} seconds.",
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var outcome = await rooms.JoinAsync(code, valid!, cancellationToken);
        switch (outcome.Status)
        {
            case JoinStatus.Joined:
                guard.RecordSuccess(roomCode, client);
                ParticipantAuth.IssueCookie(http.Response, roomCode, outcome.Token!);
                var joined = outcome.Participant!;
                await hub.Clients.Group(RoomGroups.Name(joined.RoomId)).ParticipantJoined(
                    new ParticipantInfo(joined.Id, joined.DisplayName, joined.Role, joined.IsConnected, joined.JoinedAt, HasVoted: false, VoteLatencySeconds: null));
                return TypedResults.Created(
                    $"/api/rooms/{roomCode}",
                    ToSession(roomCode, outcome.Participant!, outcome.Token!));
            case JoinStatus.RoomNotFound:
                return RoomNotFound();
            case JoinStatus.InvalidPassphrase:
                guard.RecordFailure(roomCode, client);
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
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        return TypedResults.Ok(await rooms.BuildSnapshotAsync(room, participant, cancellationToken));
    }

    private static ProblemHttpResult RoomNotFound() => RoomAccess.RoomNotFound();

    private static ParticipantSessionResponse ToSession(string code, Participant participant, string token) =>
        new(code, participant.Id, participant.DisplayName, participant.Role, token);


    private static async Task<Results<Ok<DeckChangedEvent>, ValidationProblem, ProblemHttpResult>> ChangeDeckAsync(
        string code,
        ChangeDeckRequest? request,
        RoomService rooms,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        if (!RoomRequestValidation.TryValidateDeck(
                request?.DeckKind, request?.CustomDeck, requireKind: true, out var deck, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        var outcome = await rooms.ChangeDeckAsync(room, participant, deck!, cancellationToken);
        switch (outcome.Status)
        {
            case ChangeDeckStatus.Changed:
                await hub.Clients.Group(RoomGroups.Name(room.Id)).DeckChanged(outcome.Change!);
                return TypedResults.Ok(outcome.Change!);
            case ChangeDeckStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can change the deck",
                    detail: "Ask the facilitator if the cards should change.",
                    statusCode: StatusCodes.Status403Forbidden);
            case ChangeDeckStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            case ChangeDeckStatus.VotesInProgress:
                return TypedResults.Problem(
                    title: "A round is in progress",
                    detail: "Change the deck before anyone has voted, or after a re-vote and before the first vote of the new round.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled deck-change status {outcome.Status}.");
        }
    }

    private static async Task<Results<Ok<RoomClosedEvent>, ProblemHttpResult>> CloseRoomAsync(
        string code,
        RoomService rooms,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        var outcome = await rooms.CloseAsync(room, participant, cancellationToken);
        switch (outcome.Status)
        {
            case CloseRoomStatus.Closed:
                await hub.Clients.Group(RoomGroups.Name(room.Id)).RoomClosed(outcome.Change!);
                return TypedResults.Ok(outcome.Change!);
            case CloseRoomStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can close the room",
                    detail: "Ask the facilitator if this room should be closed.",
                    statusCode: StatusCodes.Status403Forbidden);
            case CloseRoomStatus.AlreadyClosed:
                return TypedResults.Problem(
                    title: "This room is already closed",
                    detail: "History stays readable and the facilitator can still export the results.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled close status {outcome.Status}.");
        }
    }
}
