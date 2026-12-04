using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Auth;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Api.Rooms.GitHub;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

internal static partial class StoryEndpoints
{
    public const string ProblemTypePrefix = "urn:planning-poker:";

    private static void MapGitHubStoryEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/github", AddGitHubStoryAsync)
            .WithName("AddGitHubStory")
            .WithSummary("Add a story from a GitHub issue or pull request link (facilitator only).")
            .WithDescription(
                "Send one link, or up to 50 links. The link is parsed strictly and only issues of the organization are accepted; the server builds the "
                + "API address itself and reads the issue with the installation token. The title, state and body are "
                + "stored. One link: the same issue cannot be added twice to a room (409). Several links: they are added one at a "
                + "time in the order sent, the room's list fills as they land, and the answer has one result per link "
                + "(added, duplicate, invalid, not found, rate limited, error); partial success is a 200.");

        group.MapGet("/{storyId:guid}/body", GetStoryBodyAsync)
            .WithName("GetStoryBody")
            .WithSummary("The stored, sanitized description of a GitHub story (any participant of the room).")
            .WithDescription(
                "Everyone in the room sees the same description. The ETag is the body version, so a client that sends "
                + "If-None-Match gets 304 until the description changes. Reading never calls GitHub.");

        group.MapPost("/{storyId:guid}/refresh", RefreshGitHubStoryAsync)
            .WithName("RefreshGitHubStory")
            .WithSummary("Check GitHub for changes to a story's issue (facilitator only).")
            .WithDescription(
                "A conditional request, so an unchanged issue costs no GitHub rate limit. If the issue was deleted or "
                + "the app can no longer see it, the stored body is cleared and the title is kept.");
    }

    /// <summary>The most links one request may carry.</summary>
    public const int MaxBulkLinks = 50;

    private static async Task<Results<Ok<StoriesChangedEvent>, Ok<BulkAddResponse>, ValidationProblem, ProblemHttpResult>> AddGitHubStoryAsync(
        string code,
        AddGitHubStoryRequest? request,
        RoomService rooms,
        GitHubStoryService gitHubStories,
        IOptions<GitHubOptions> github,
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

        if (request?.Links is { } links)
        {
            if (request.Link is not null)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["Links"] = ["Send either one link or a list of links, not both."],
                });
            }

            if (links.Count == 0 || links.Count > MaxBulkLinks)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["Links"] = [string.Create(CultureInfo.InvariantCulture, $"Send between 1 and {MaxBulkLinks} links at a time.")],
                });
            }

            var group = hub.Clients.Group(RoomGroups.Name(room.Id));
            var many = await gitHubStories.AddManyAsync(
                room,
                participant,
                [.. links.Select(link => link ?? string.Empty)],
                change => new ValueTask(group.StoriesChanged(change)),
                cancellationToken);
            return many.Response is { } response
                ? TypedResults.Ok(response)
                : Widen(await CompleteGitHubAsync(room, new GitHubStoryOutcome(many.Status), github.Value.Organization, hub, http));
        }

        var outcome = await gitHubStories.AddAsync(room, participant, request?.Link, cancellationToken);
        return Widen(await CompleteGitHubAsync(room, outcome, github.Value.Organization, hub, http));
    }

    private static Results<Ok<StoriesChangedEvent>, Ok<BulkAddResponse>, ValidationProblem, ProblemHttpResult> Widen(
        Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult> result) => result.Result switch
        {
            Ok<StoriesChangedEvent> ok => ok,
            ValidationProblem invalid => invalid,
            ProblemHttpResult problem => problem,
            _ => throw new InvalidOperationException("Unexpected result type."),
        };

    private static async Task<Results<Ok<StoryBodyResponse>, StatusCodeHttpResult, ProblemHttpResult>> GetStoryBodyAsync(
        string code,
        Guid storyId,
        RoomService rooms,
        GitHubStoryService gitHubStories,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, _))
        {
            return problem!;
        }

        var body = await gitHubStories.GetBodyAsync(room, storyId, cancellationToken);
        if (body is null)
        {
            return TypedResults.Problem(
                title: "Story not found",
                detail: "That GitHub story is not in this room.",
                statusCode: StatusCodes.Status404NotFound);
        }

        // Private to the signed-in browser, but it may keep a copy and ask again with If-None-Match.
        var etag = $"\"{body.BodyVersion.ToString(CultureInfo.InvariantCulture)}\"";
        http.Response.Headers.CacheControl = "private, no-cache";
        http.Response.Headers.ETag = etag;
        http.Response.Headers.XContentTypeOptions = "nosniff";
        if (http.Request.Headers.IfNoneMatch.ToString().Split(',').Any(candidate => candidate.Trim() is var c && (c == etag || c == "W/" + etag)))
        {
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        }

        return TypedResults.Ok(body);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> RefreshGitHubStoryAsync(
        string code,
        Guid storyId,
        RoomService rooms,
        GitHubStoryService gitHubStories,
        IOptions<GitHubOptions> github,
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

        var outcome = await gitHubStories.RefreshAsync(room, participant, storyId, cancellationToken);
        return await CompleteGitHubAsync(room, outcome, github.Value.Organization, hub, http);
    }

    private static async Task<Results<Ok<StoriesChangedEvent>, ValidationProblem, ProblemHttpResult>> CompleteGitHubAsync(
        Room room,
        GitHubStoryOutcome outcome,
        string organization,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http)
    {
        // A refresh that found the issue gone still changed the story (the body is cleared): tell the room, then say why.
        if (outcome.Change is not null)
        {
            await hub.Clients.Group(RoomGroups.Name(room.Id)).StoriesChanged(outcome.Change);
        }

        switch (outcome.Status)
        {
            case GitHubStoryStatus.Changed:
                return TypedResults.Ok(outcome.Change!);
            case GitHubStoryStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can manage stories",
                    detail: "Ask the facilitator to add or refresh a story from GitHub.",
                    statusCode: StatusCodes.Status403Forbidden);
            case GitHubStoryStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "Room is closed",
                    detail: "This room no longer accepts changes.",
                    statusCode: StatusCodes.Status409Conflict);
            case GitHubStoryStatus.StoryNotFound:
                return TypedResults.Problem(
                    title: "Story not found",
                    detail: "That story is not in this room.",
                    statusCode: StatusCodes.Status404NotFound);
            case GitHubStoryStatus.NotGitHubStory:
                return GitHubProblem(
                    "not-a-github-story",
                    "Not a GitHub story",
                    "This story was typed in, so there is nothing to refresh from GitHub.",
                    StatusCodes.Status409Conflict);
            case GitHubStoryStatus.InvalidLink:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["Link"] = [outcome.Message ?? "Paste a link to a GitHub issue or pull request."],
                });
            case GitHubStoryStatus.StoryLimit:
                return GitHubProblem(
                    "story-limit",
                    "Too many stories",
                    string.Create(CultureInfo.InvariantCulture, $"A room holds at most {GitHubStoryService.MaxStoriesPerRoom} stories."),
                    StatusCodes.Status409Conflict);
            case GitHubStoryStatus.Duplicate:
                return TypedResults.Problem(
                    title: "Already in this room",
                    detail: string.Create(CultureInfo.InvariantCulture, $"Already in this room as story {outcome.Position}."),
                    statusCode: StatusCodes.Status409Conflict,
                    type: ProblemTypePrefix + "story-duplicate",
                    extensions: new Dictionary<string, object?>
                    {
                        ["storyId"] = outcome.StoryId,
                        ["position"] = outcome.Position,
                    });
            case GitHubStoryStatus.TooManyFetches:
                var waitAdvice = GitHubFetchLimiter.WaitAdvice(
                    outcome.RetryAt is { } retryAt ? (int)Math.Ceiling((retryAt - TimeProvider.System.GetUtcNow()).TotalSeconds) : null);
                return RateLimited(
                    http,
                    outcome.RetryAt,
                    "github-fetch-limit",
                    "Slow down a little",
                    char.ToUpperInvariant(waitAdvice[0]) + waitAdvice[1..]);
            case GitHubStoryStatus.GitHubRateLimited:
                return RateLimited(
                    http,
                    outcome.RetryAt,
                    "github-rate-limited",
                    "GitHub is limiting requests",
                    "GitHub's rate limit for this app is used up for now.");
            case GitHubStoryStatus.NotOnGitHub:
                return GitHubProblem(
                    "github-not-found",
                    "Not found on GitHub",
                    $"Not found, or the app is not installed on {outcome.Repository}. Ask an org owner to add the repository to the app's installation.",
                    StatusCodes.Status404NotFound);
            case GitHubStoryStatus.Gone:
                return GitHubProblem(
                    "github-gone",
                    "Deleted on GitHub",
                    "That issue was deleted on GitHub. The title stays; the description is cleared.",
                    StatusCodes.Status410Gone);
            case GitHubStoryStatus.NotConfigured:
                return GitHubProblem(
                    "github-not-configured",
                    "GitHub is not set up",
                    $"This server is not connected to GitHub as an app for {organization}, so issues cannot be read.",
                    StatusCodes.Status503ServiceUnavailable);
            case GitHubStoryStatus.Unavailable:
                return GitHubProblem(
                    "github-unavailable",
                    "GitHub is unavailable",
                    "Could not reach GitHub just now. Try again in a moment.",
                    StatusCodes.Status502BadGateway);
            default:
                throw new InvalidOperationException($"Unhandled GitHub story status {outcome.Status}.");
        }
    }

    private static ProblemHttpResult GitHubProblem(string type, string title, string detail, int status) =>
        TypedResults.Problem(title: title, detail: detail, statusCode: status, type: ProblemTypePrefix + type);

    private static ProblemHttpResult RateLimited(HttpContext http, DateTimeOffset? retryAt, string type, string title, string detail)
    {
        var seconds = retryAt is { } at
            ? (int)Math.Clamp(Math.Ceiling((at - DateTimeOffset.UtcNow).TotalSeconds), 1, 3600)
            : 60;
        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return TypedResults.Problem(
            title: title,
            detail: retryAt is { } reset
                ? $"{detail} Try again after {reset.ToUniversalTime():HH:mm} UTC."
                : detail,
            statusCode: StatusCodes.Status429TooManyRequests,
            type: ProblemTypePrefix + type,
            extensions: new Dictionary<string, object?> { ["retryAfterSeconds"] = seconds });
    }
}
