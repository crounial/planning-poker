using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

internal static class StoryEndpoints
{
    public static IEndpointRouteBuilder MapStoryEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/rooms/{code}/stories").WithTags("Stories");

        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapPost("/", AddStoryAsync)
            .WithName("AddStory")
            .WithSummary("Add a story to the backlog (facilitator only).")
            .WithDescription("The new story starts as pending and does not become current until it is selected.");

        group.MapPut("/order", ReorderStoriesAsync)
            .WithName("ReorderStories")
            .WithSummary("Set the display order of every story (facilitator only).");

        group.MapPatch("/{storyId:guid}", EditStoryAsync)
            .WithName("EditStory")
            .WithSummary("Change a story's title and description (facilitator only).")
            .WithDescription("A completed story keeps its final estimate when renamed.");

        group.MapPost("/{storyId:guid}/select", SelectStoryAsync)
            .WithName("SelectStory")
            .WithSummary("Make a story the one being estimated (facilitator only).")
            .WithDescription(
                "Refused while the current story has votes that have not been revealed. "
                + "A pending or skipped story starts voting; a revealed story is shown again and keeps its estimate.");

        group.MapPost("/{storyId:guid}/skip", SkipStoryAsync)
            .WithName("SkipStory")
            .WithSummary("Skip a story (facilitator only).")
            .WithDescription(
                "Refused for a story that already has a revealed estimate. "
                + "Skipping the current story moves the board to the next pending one, if any.");

        return app;
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> AddStoryAsync(
        string code,
        StoryDraftRequest? request,
        RoomService rooms,
        StoryService stories,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!RoomRequestValidation.TryValidate(request, out var draft, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await ExecuteAsync(
            code, rooms, http,
            (room, participant) => stories.AddAsync(room, participant, draft!, cancellationToken),
            hub, cancellationToken);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> EditStoryAsync(
        string code,
        Guid storyId,
        StoryDraftRequest? request,
        RoomService rooms,
        StoryService stories,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!RoomRequestValidation.TryValidate(request, out var draft, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await ExecuteAsync(
            code, rooms, http,
            (room, participant) => stories.EditAsync(room, participant, storyId, draft!, cancellationToken),
            hub, cancellationToken);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> ReorderStoriesAsync(
        string code,
        ReorderStoriesRequest? request,
        RoomService rooms,
        StoryService stories,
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

        var existing = (await rooms.BuildSnapshotAsync(room, participant, cancellationToken))
            .Stories.Select(s => s.Id).ToList();
        if (!RoomRequestValidation.TryValidate(request, existing, out var order, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await CompleteAsync(
            room, stories.ReorderAsync(room, participant, order!, cancellationToken), hub);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> SelectStoryAsync(
        string code,
        Guid storyId,
        RoomService rooms,
        StoryService stories,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        return await ExecuteAsync(
            code, rooms, http,
            (room, participant) => stories.SelectAsync(room, participant, storyId, cancellationToken),
            hub, cancellationToken);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> SkipStoryAsync(
        string code,
        Guid storyId,
        RoomService rooms,
        StoryService stories,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        return await ExecuteAsync(
            code, rooms, http,
            (room, participant) => stories.SkipAsync(room, participant, storyId, cancellationToken),
            hub, cancellationToken);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> ExecuteAsync(
        string code,
        RoomService rooms,
        HttpContext http,
        Func<Room, Participant, Task<StoryCommandOutcome>> run,
        IHubContext<RoomHub, IRoomClient> hub,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        return await CompleteAsync(room, run(room, participant), hub);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> CompleteAsync(
        Room room,
        Task<StoryCommandOutcome> work,
        IHubContext<RoomHub, IRoomClient> hub)
    {
        var outcome = await work;
        switch (outcome.Status)
        {
            case StoryCommandStatus.Changed:
                await hub.Clients.Group(RoomGroups.Name(room.Id)).StoriesChanged(outcome.Change!);
                if (outcome.Timer is not null)
                {
                    await hub.Clients.Group(RoomGroups.Name(room.Id)).TimerChanged(new TimerChangedEvent(outcome.Timer));
                }

                return TypedResults.Ok(outcome.Change!);
            case StoryCommandStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can manage stories",
                    detail: "Ask the facilitator to add, edit, skip, or select a story.",
                    statusCode: StatusCodes.Status403Forbidden);
            case StoryCommandStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            case StoryCommandStatus.NotFound:
                return TypedResults.Problem(
                    title: "Story not found",
                    detail: "That story is not in this room.",
                    statusCode: StatusCodes.Status404NotFound);
            case StoryCommandStatus.VotesInProgress:
                return TypedResults.Problem(
                    title: "A round is in progress",
                    detail: "Finish or skip the current story before estimating another.",
                    statusCode: StatusCodes.Status409Conflict);
            case StoryCommandStatus.AlreadyComplete:
                return TypedResults.Problem(
                    title: "Story already estimated",
                    detail: "A revealed story keeps its estimate. Select it to look at the result, or start a re-vote.",
                    statusCode: StatusCodes.Status409Conflict);
            case StoryCommandStatus.InvalidOrder:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["StoryIds"] = ["StoryIds must list every story in the room exactly once."],
                });
            default:
                throw new InvalidOperationException($"Unhandled story-command status {outcome.Status}.");
        }
    }
}
