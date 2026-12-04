using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Api.Rooms.GitHub;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

internal static partial class StoryEndpoints
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 100;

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

        group.MapGet("/", ListStoriesAsync)
            .WithName("ListStories")
            .WithSummary("Page through the stories of one tab (any participant).")
            .WithDescription(
                "tab is active (still to do, plus the story on the board), completed (revealed or skipped), or all. "
                + "offset starts at 0 and limit is 1 to 100 (default 50). Items are in display order.");

        group.MapDelete("/{storyId:guid}", DeleteStoryAsync)
            .WithName("DeleteStory")
            .WithSummary("Delete a story that has no votes (facilitator only).")
            .WithDescription(
                "Refused once anyone has cast a card on the story in any round. "
                + "Deleting the story on the board moves the board to the next pending one, if any.");

        group.MapPut("/order", ReorderStoriesAsync)
            .WithName("ReorderStories")
            .WithSummary("Set the display order of some or all stories (facilitator only).")
            .WithDescription(
                "The listed stories take over the places those stories already hold, in the order given, so a tab that "
                + "shows only some stories can reorder them and leave the rest where they are.");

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

        MapGitHubStoryEndpoints(group);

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
        // Who may ask comes before what was asked: a caller without a session learns nothing about the body rules.
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        if (!RoomRequestValidation.TryValidate(request, out var draft, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await CompleteAsync(room, stories.AddAsync(room, participant, draft!, cancellationToken), hub);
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
        // Who may ask comes before what was asked: a caller without a session learns nothing about the body rules.
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        if (!RoomRequestValidation.TryValidate(request, out var draft, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await CompleteAsync(room, stories.EditAsync(room, participant, storyId, draft!, cancellationToken), hub);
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

        if (!RoomRequestValidation.TryValidate(request, out var order, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await CompleteAsync(
            room, stories.ReorderAsync(room, participant, order!, cancellationToken), hub);
    }

    private static async Task<Results<Ok<StoryPage>, ValidationProblem, ProblemHttpResult>> ListStoriesAsync(
        string code,
        string? tab,
        int? offset,
        int? limit,
        RoomService rooms,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var parsedTab = StoryTab.Active;
        if (tab is not null
            && (!Enum.TryParse(tab, ignoreCase: true, out parsedTab) || !Enum.IsDefined(parsedTab) || int.TryParse(tab, out _)))
        {
            errors[nameof(tab)] = ["tab must be active, completed, or all."];
        }

        if (offset is < 0)
        {
            errors[nameof(offset)] = ["offset must be 0 or more."];
        }

        if (limit is < 1 or > MaxPageSize)
        {
            errors[nameof(limit)] = [$"limit must be between 1 and {MaxPageSize}."];
        }

        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, _))
        {
            return problem!;
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        return TypedResults.Ok(await rooms.GetStoryPageAsync(
            room, parsedTab, offset ?? 0, limit ?? DefaultPageSize, cancellationToken));
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> DeleteStoryAsync(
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
            (room, participant) => stories.DeleteAsync(room, participant, storyId, cancellationToken),
            hub, cancellationToken);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> SelectStoryAsync(
        string code,
        Guid storyId,
        RoomService rooms,
        StoryService stories,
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

        var result = await CompleteAsync(room, stories.SelectAsync(room, participant, storyId, cancellationToken), hub);
        if (result.Result is not Ok<StoriesChangedEvent>)
        {
            return result;
        }

        // A story from GitHub whose stored copy is old is checked again now, quietly: the room is told only if it changed.
        var refreshed = await gitHubStories.RefreshIfStaleAsync(room, participant, storyId, cancellationToken);
        if (refreshed?.Change is not { } change)
        {
            return result;
        }

        await hub.Clients.Group(RoomGroups.Name(room.Id)).StoriesChanged(change);
        return TypedResults.Ok(change);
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
                    detail: "Ask the facilitator to add, edit, reorder, skip, select, or delete a story.",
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
            case StoryCommandStatus.HasVotes:
                return TypedResults.Problem(
                    title: "Story has votes",
                    detail: "Only a story nobody has voted on can be deleted. Skip it to take it off the list.",
                    statusCode: StatusCodes.Status409Conflict);
            case StoryCommandStatus.InvalidOrder:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["StoryIds"] = ["StoryIds must name stories in this room, each once."],
                });
            default:
                throw new InvalidOperationException($"Unhandled story-command status {outcome.Status}.");
        }
    }
}
