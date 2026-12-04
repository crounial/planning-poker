using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Api.Rooms;

namespace PlanningPoker.Api.Voting;

internal static class VoteEndpoints
{
    private const int MaxCardLength = 32;

    public static IEndpointRouteBuilder MapVoteEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/rooms/{code}").WithTags("Voting");

        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapPost("/votes", CastVoteAsync)
            .WithName("CastVote")
            .WithSummary("Cast, or change, your card for the current story.")
            .WithDescription(
                "Votes stay hidden from everyone else until the facilitator reveals. Observers cannot vote. "
                + "Other participants only learn that you have voted, never which card.");

        group.MapPost("/reveal", RevealAsync)
            .WithName("RevealVotes")
            .WithSummary("Reveal every card of the current round (facilitator only).")
            .WithDescription("Returns each vote and the statistics, and pushes the same result to everyone in the room.");

        group.MapPost("/revote", RevoteAsync)
            .WithName("Revote")
            .WithSummary("Start a new voting round on the same story (facilitator only).")
            .WithDescription(
                "Clears the current cards and increments the round. Votes from earlier rounds are kept. "
                + "The story must already be revealed.");

        group.MapPost("/clear-votes", ClearVotesAsync)
            .WithName("ClearVotes")
            .WithSummary("Wipe the hidden cards of the current round (facilitator only).")
            .WithDescription(
                "Removes every card cast so far in the round that is still hidden, keeps the round number, and restarts "
                + "the round's clock. Refused once the round is revealed (use a re-vote) and when nobody has voted.");

        return app;
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> CastVoteAsync(
        string code,
        CastVoteRequest? request,
        RoomService rooms,
        VoteService votes,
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

        var card = request?.Card?.Trim();
        if (string.IsNullOrEmpty(card) || card.Length > MaxCardLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Card"] = [$"Card is required and at most {MaxCardLength} characters."],
            });
        }

        var outcome = await votes.CastVoteAsync(room, participant, card, cancellationToken);
        switch (outcome.Status)
        {
            case VoteStatus.Recorded:
                await hub.Clients.Group(RoomGroups.Name(room.Id))
                    .VoteCast(new VoteCastEvent(participant.Id, outcome.StoryId, outcome.Round, outcome.LatencySeconds));
                return TypedResults.NoContent();
            case VoteStatus.UnknownCard:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["Card"] = ["That card is not in this room's deck."],
                });
            case VoteStatus.ObserverCannotVote:
                return TypedResults.Problem(
                    title: "Observers cannot vote",
                    detail: "You joined as an observer, so you can watch the board but not vote.",
                    statusCode: StatusCodes.Status403Forbidden);
            case VoteStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts votes.",
                    statusCode: StatusCodes.Status409Conflict);
            case VoteStatus.NotVoting:
                return TypedResults.Problem(
                    title: "Voting is closed",
                    detail: "The cards for this story have been revealed, so votes can no longer change.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled vote status {outcome.Status}.");
        }
    }

    private static async Task<Results<Ok<RevealedResult>, ProblemHttpResult>> RevealAsync(
        string code,
        RoomService rooms,
        VoteService votes,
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

        var outcome = await votes.RevealAsync(room, participant, cancellationToken);
        switch (outcome.Status)
        {
            case RevealStatus.Revealed:
                await hub.Clients.Group(RoomGroups.Name(room.Id)).Revealed(outcome.Result!);
                await BroadcastTimerAsync(hub, room.Id, outcome.Timer);
                return TypedResults.Ok(outcome.Result!);
            case RevealStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can reveal",
                    detail: "Ask the facilitator to reveal the cards.",
                    statusCode: StatusCodes.Status403Forbidden);
            case RevealStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            case RevealStatus.AlreadyRevealed:
                return TypedResults.Problem(
                    title: "Already revealed",
                    detail: "The cards for this story are already showing.",
                    statusCode: StatusCodes.Status409Conflict);
            case RevealStatus.NoVotes:
                return TypedResults.Problem(
                    title: "No votes yet",
                    detail: "Nobody has voted, so there is nothing to reveal.",
                    statusCode: StatusCodes.Status409Conflict);
            case RevealStatus.NoStory:
                return TypedResults.Problem(
                    title: "Nothing to reveal",
                    detail: "There is no story open for voting.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled reveal status {outcome.Status}.");
        }
    }


    private static async Task<Results<Ok<RoundReset>, ProblemHttpResult>> RevoteAsync(
        string code,
        RoomService rooms,
        VoteService votes,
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

        var outcome = await votes.RevoteAsync(room, participant, cancellationToken);
        switch (outcome.Status)
        {
            case RevoteStatus.Started:
                await hub.Clients.Group(RoomGroups.Name(room.Id)).RoundReset(outcome.Reset!);
                await BroadcastTimerAsync(hub, room.Id, outcome.Timer);
                return TypedResults.Ok(outcome.Reset!);
            case RevoteStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can start a new round",
                    detail: "Ask the facilitator to start a re-vote.",
                    statusCode: StatusCodes.Status403Forbidden);
            case RevoteStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            case RevoteStatus.NotRevealed:
                return TypedResults.Problem(
                    title: "The cards are still hidden",
                    detail: "A new round can start only after this one has been revealed.",
                    statusCode: StatusCodes.Status409Conflict);
            case RevoteStatus.NoStory:
                return TypedResults.Problem(
                    title: "Nothing to re-vote",
                    detail: "There is no revealed story to vote on again.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled re-vote status {outcome.Status}.");
        }
    }

    private static async Task<Results<Ok<RoundReset>, ProblemHttpResult>> ClearVotesAsync(
        string code,
        RoomService rooms,
        VoteService votes,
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

        var outcome = await votes.ClearVotesAsync(room, participant, cancellationToken);
        switch (outcome.Status)
        {
            case ClearVotesStatus.Cleared:
                await hub.Clients.Group(RoomGroups.Name(room.Id)).RoundReset(outcome.Reset!);
                return TypedResults.Ok(outcome.Reset!);
            case ClearVotesStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can clear votes",
                    detail: "Ask the facilitator to clear the cards.",
                    statusCode: StatusCodes.Status403Forbidden);
            case ClearVotesStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            case ClearVotesStatus.AlreadyRevealed:
                return TypedResults.Problem(
                    title: "The cards are already showing",
                    detail: "Votes can be cleared only while they are hidden. Start a re-vote instead.",
                    statusCode: StatusCodes.Status409Conflict);
            case ClearVotesStatus.NoVotes:
                return TypedResults.Problem(
                    title: "No votes to clear",
                    detail: "Nobody has voted in this round.",
                    statusCode: StatusCodes.Status409Conflict);
            case ClearVotesStatus.NoStory:
                return TypedResults.Problem(
                    title: "Nothing to clear",
                    detail: "There is no story open for voting.",
                    statusCode: StatusCodes.Status409Conflict);
            default:
                throw new InvalidOperationException($"Unhandled clear-votes status {outcome.Status}.");
        }
    }

    private static Task BroadcastTimerAsync(IHubContext<RoomHub, IRoomClient> hub, Guid roomId, TimerInfo? timer)
    {
        return timer is null
            ? Task.CompletedTask
            : hub.Clients.Group(RoomGroups.Name(roomId)).TimerChanged(new TimerChangedEvent(timer));
    }
}
