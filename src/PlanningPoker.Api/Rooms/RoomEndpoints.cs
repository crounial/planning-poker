using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Hosting;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Api.Rooms.GitHub;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

internal static class RoomEndpoints
{
    public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/rooms").WithTags("Rooms");

        // Responses carry room state for one signed-in person: never cache them.
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapPost("/", CreateRoomAsync)
            .RequireRateLimiting(HostingSetup.CreateRoomPolicy)
            .WithName("CreateRoom")
            .WithSummary("Create a room and become its facilitator (needs a GitHub sign-in).")
            .WithDescription(
                "Returns the join code. Who you are comes from the sign-in session; the display name is your GitHub name (else login).");

        group.MapPost("/{code}/join", JoinRoomAsync)
            .WithName("JoinRoom")
            .WithSummary("Join a room by code as a voter or observer (needs a GitHub sign-in).")
            .WithDescription(
                "201 for a new participant. 200 when you were already in the room (same participant, same role, no passphrase needed). "
                + "Your name and avatar come from your GitHub account.");

        group.MapGet("/{code}", GetRoomAsync)
            .WithName("GetRoom")
            .WithSummary("Current room snapshot for a participant.")
            .WithDescription(
                "Requires the GitHub sign-in session and being a participant of the room.");

        group.MapPost("/{code}/facilitator", ChangeFacilitatorAsync)
            .WithName("ChangeFacilitator")
            .WithSummary("Take the facilitator role, or hand it to another online participant.")
            .WithDescription(
                "An empty body (or your own participantId) takes the role: any participant may, and the previous facilitator becomes a voter. "
                + "A participantId of someone else hands the role over: only the current facilitator may, and the person must be online. "
                + "Answers with your snapshot. One change per person every 3 seconds (429 with Retry-After).");

        group.MapPut("/{code}/deck", ChangeDeckAsync)
            .WithName("ChangeDeck")
            .WithSummary("Change the room's card deck (facilitator only).")
            .WithDescription(
                "Refused while votes are in, or while a revealed result is showing (those cards have to stay valid). "
                + "Allowed before the first vote, or after a re-vote and before anyone votes again.");

        group.MapPut("/{code}/github-repository", ChangeGitHubRepositoryAsync)
            .WithName("ChangeGitHubRepository")
            .WithSummary("Set or clear the room's default GitHub repository (facilitator only).")
            .WithDescription(
                "With a default repository, #123 (or 123) means that repository's issue when adding stories. Send owner/repo, a github.com link to the repository, or just the repository's name (the organization is assumed). "
                + "Only repositories of the organization are accepted. An empty or missing repository clears it. Everyone in the room is told.");

        group.MapPost("/{code}/close", CloseRoomAsync)
            .WithName("CloseRoom")
            .WithSummary("Close the room (facilitator only).")
            .WithDescription(
                "No further votes or changes are accepted. History stays readable and the facilitator can still export.");

        return app;
    }

    private static async Task<Results<
        Created<ParticipantSessionResponse>,
        ValidationProblem,
        ProblemHttpResult>> CreateRoomAsync(
        CreateRoomRequest? request,
        RoomService rooms,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var user = await RoomAccess.TryGetUserAsync(http, p => problem = p, cancellationToken);
        if (user is null)
        {
            return problem!;
        }

        if (!RoomRequestValidation.TryValidate(request, out var valid, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        var created = await rooms.CreateRoomAsync(valid!, user, cancellationToken);
        var body = ToSession(created.Room.Code, created.Facilitator);
        return TypedResults.Created($"/api/rooms/{created.Room.Code}", body);
    }

    private static async Task<Results<
        Created<ParticipantSessionResponse>,
        Ok<ParticipantSessionResponse>,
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
        ProblemHttpResult? problem = null;
        var user = await RoomAccess.TryGetUserAsync(http, p => problem = p, cancellationToken);
        if (user is null)
        {
            return problem!;
        }

        // The body is optional: joining as a voter needs nothing but being signed in.
        if (!RoomRequestValidation.TryValidate(request ?? new JoinRoomRequest(null, null), out var valid, out var errors))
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

        var outcome = await rooms.JoinAsync(code, user, valid!, cancellationToken);
        switch (outcome.Status)
        {
            case JoinStatus.Joined:
                guard.RecordSuccess(roomCode, client);
                var joined = outcome.Participant!;
                await hub.Clients.Group(RoomGroups.Name(joined.RoomId)).ParticipantJoined(
                    new ParticipantInfo(
                        joined.Id,
                        joined.DisplayName,
                        joined.Role,
                        joined.IsConnected,
                        joined.JoinedAt,
                        HasVoted: false,
                        VoteLatencySeconds: null,
                        Login: user.Login,
                        AvatarUrl: user.AvatarUrl));
                return TypedResults.Created($"/api/rooms/{roomCode}", ToSession(roomCode, joined));
            case JoinStatus.Resumed:
                return TypedResults.Ok(ToSession(roomCode, outcome.Participant!));
            case JoinStatus.RoomNotFound:
                return RoomNotFound();
            case JoinStatus.RoomArchived:
                return RoomAccess.RoomArchived();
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

    private static ParticipantSessionResponse ToSession(string code, Participant participant) =>
        new(code, participant.Id, participant.DisplayName, participant.Role);

    private static async Task<Results<Ok<RoomSnapshot>, ProblemHttpResult>> ChangeFacilitatorAsync(
        string code,
        FacilitatorChangeRequest? request,
        RoomService rooms,
        FacilitatorService facilitators,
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

        var outcome = await facilitators.ChangeAsync(room, participant, request?.ParticipantId, cancellationToken);
        switch (outcome.Status)
        {
            case FacilitatorChangeStatus.Changed:
                await hub.Clients.Group(RoomGroups.Name(room.Id)).FacilitatorChanged(outcome.Change!);
                break;
            case FacilitatorChangeStatus.Unchanged:
                break;
            case FacilitatorChangeStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            case FacilitatorChangeStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can hand the role over",
                    detail: "You can take the facilitator role yourself instead.",
                    statusCode: StatusCodes.Status403Forbidden);
            case FacilitatorChangeStatus.TargetNotFound:
                return TypedResults.Problem(
                    title: "Participant not found",
                    detail: "That person is not in this room.",
                    statusCode: StatusCodes.Status404NotFound);
            case FacilitatorChangeStatus.TargetUnavailable:
                return TypedResults.Problem(
                    title: "That person is offline",
                    detail: "The facilitator role can only be handed to someone who is online.",
                    statusCode: StatusCodes.Status409Conflict);
            case FacilitatorChangeStatus.TooSoon:
                var seconds = Math.Max(1, (int)Math.Ceiling(outcome.RetryAfter!.Value.TotalSeconds));
                http.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return TypedResults.Problem(
                    title: "Too many facilitator changes",
                    detail: $"Wait {seconds} seconds before changing the facilitator again.",
                    statusCode: StatusCodes.Status429TooManyRequests);
            default:
                throw new InvalidOperationException($"Unhandled facilitator status {outcome.Status}.");
        }

        var snapshot = await rooms.BuildSnapshotForAsync(participant.Id, cancellationToken);
        return snapshot is null ? RoomAccess.RoomNotFound() : TypedResults.Ok(snapshot);
    }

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

    private static async Task<Results<Ok<GitHubRepositoryChangedEvent>, ValidationProblem, ProblemHttpResult>> ChangeGitHubRepositoryAsync(
        string code,
        ChangeGitHubRepositoryRequest? request,
        RoomService rooms,
        GitHubStoryService gitHubStories,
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

        var outcome = await gitHubStories.ChangeDefaultRepositoryAsync(room, participant, request?.Repository, cancellationToken);
        switch (outcome.Status)
        {
            case GitHubDefaultRepositoryStatus.Changed:
                var change = new GitHubRepositoryChangedEvent(outcome.Repository);
                await hub.Clients.Group(RoomGroups.Name(room.Id)).GitHubRepositoryChanged(change);
                return TypedResults.Ok(change);
            case GitHubDefaultRepositoryStatus.Invalid:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["Repository"] = [outcome.Message ?? "That is not a repository."],
                });
            case GitHubDefaultRepositoryStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can set the repository",
                    detail: "Ask the facilitator to set the room's default repository.",
                    statusCode: StatusCodes.Status403Forbidden);
            case GitHubDefaultRepositoryStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled repository status {outcome.Status}.");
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
