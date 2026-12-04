using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Auth;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms.GitHub;

internal enum GitHubStoryStatus
{
    /// <summary>The story was added or its stored copy was updated (see the change).</summary>
    Changed,
    RoomClosed,
    NotFacilitator,

    /// <summary>The story is not in this room.</summary>
    StoryNotFound,

    /// <summary>The story was typed in by hand: there is nothing to refresh.</summary>
    NotGitHubStory,
    InvalidLink,
    Duplicate,
    StoryLimit,

    /// <summary>This person fetched too much too quickly (our own limit).</summary>
    TooManyFetches,

    /// <summary>GitHub answered 404 or 403: no such issue, or the app is not installed on the repository.</summary>
    NotOnGitHub,

    /// <summary>GitHub answered 410: the issue was deleted.</summary>
    Gone,

    /// <summary>GitHub's own rate limit is used up for now.</summary>
    GitHubRateLimited,
    Unavailable,
    NotConfigured,
}

/// <param name="Status">What happened.</param>
/// <param name="Change">The new story list, when something changed and the room should be told.</param>
/// <param name="Message">Plain words for the person, for a refused link.</param>
/// <param name="StoryId">The story a duplicate refers to.</param>
/// <param name="Position">Where that story is in the room (1 is first).</param>
/// <param name="RetryAt">When a rate-limited call may be tried again.</param>
/// <param name="Repository">The owner/repo a not-found answer is about.</param>
/// <param name="Key">For an added story: <c>owner/repo#123</c>.</param>
/// <param name="Title">For an added story: its title.</param>
internal sealed record GitHubStoryOutcome(
    GitHubStoryStatus Status,
    StoriesChangedEvent? Change = null,
    string? Message = null,
    Guid? StoryId = null,
    int? Position = null,
    DateTimeOffset? RetryAt = null,
    string? Repository = null,
    string? Key = null,
    string? Title = null);

internal enum GitHubDefaultRepositoryStatus
{
    Changed,
    RoomClosed,
    NotFacilitator,
    Invalid,
}

internal sealed record GitHubDefaultRepositoryOutcome(
    GitHubDefaultRepositoryStatus Status,
    string? Repository = null,
    string? Message = null);

/// <summary>The result of adding many links: <see cref="GitHubStoryStatus.Changed"/> means "it ran" (links may still have failed).</summary>
internal sealed record GitHubBulkOutcome(GitHubStoryStatus Status, BulkAddResponse? Response = null);

/// <summary>
/// Stories made from GitHub issues and pull requests: add one from a pasted link, and refresh the stored copy. The
/// facilitator pastes a link; the server parses it strictly, builds the API address itself, and asks GitHub with the
/// installation token (never anything a person sends). Only the title, state, kind and body are kept.
/// </summary>
internal sealed class GitHubStoryService(
    PlanningPokerDbContext db,
    RoomService rooms,
    GitHubIssueReader reader,
    GitHubFetchLimiter limiter,
    IOptions<GitHubOptions> github,
    TimeProvider clock)
{
    public const int MaxStoriesPerRoom = 500;
    public const int MaxTitleLength = 200;

    /// <summary>A stored copy older than this is checked again when the story is selected.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The stored description of one GitHub story of the room, or null when the room has no such GitHub story. Reading
    /// never calls GitHub. A story whose issue is gone or hidden has an empty body (the title stays).
    /// </summary>
    public async Task<StoryBodyResponse?> GetBodyAsync(Room room, Guid storyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);

        var story = await db.Stories
            .AsNoTracking()
            .Where(s => s.RoomId == room.Id && s.Id == storyId && s.Source == StorySource.GitHubIssue)
            .Select(s => new { s.Id, s.HasBody, s.BodyVersion, s.BodyTruncated })
            .SingleOrDefaultAsync(cancellationToken);
        if (story is null)
        {
            return null;
        }

        var html = story.HasBody
            ? await db.StoryBodies
                .AsNoTracking()
                .Where(b => b.StoryId == storyId)
                .Select(b => b.Html)
                .SingleOrDefaultAsync(cancellationToken) ?? string.Empty
            : string.Empty;
        return new StoryBodyResponse(story.Id, story.BodyVersion, html, story.BodyTruncated);
    }

    public async Task<GitHubStoryOutcome> AddAsync(
        Room room,
        Participant participant,
        string? link,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role) || participant.UserId is not Guid userId)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.NotFacilitator);
        }

        var organization = github.Value.Organization;
        var parsed = GitHubIssueLinkParser.Parse(link, organization, room.DefaultGitHubRepository);
        if (!parsed.IsValid)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.InvalidLink, Message: parsed.Message(organization));
        }

        if (await db.Stories.CountAsync(s => s.RoomId == room.Id, cancellationToken) >= MaxStoriesPerRoom)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.StoryLimit);
        }

        // Already here? Answer before spending a GitHub call.
        var sameName = await FindByNameAsync(room.Id, parsed, cancellationToken);
        if (sameName is not null)
        {
            return await DuplicateAsync(room.Id, sameName, cancellationToken);
        }

        if (limiter.TryAcquire(userId) is { } wait)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.TooManyFetches, RetryAt: clock.GetUtcNow() + wait);
        }

        var result = await reader.ReadAsync(parsed.Owner, parsed.Repo, parsed.Number, null, cancellationToken);
        var failure = FailureFor(result, parsed.Key);
        if (failure is not null)
        {
            return failure;
        }

        var issue = result.Issue!;
        if (!issue.Owner.Equals(organization, StringComparison.OrdinalIgnoreCase))
        {
            // A moved issue can land in another account.
            return new GitHubStoryOutcome(
                GitHubStoryStatus.InvalidLink,
                Message: $"Only issues in {organization} can be added.");
        }

        var body = IssueHtmlSanitizer.Sanitize(issue.BodyHtml, issue.HtmlUrl);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        if (tracked.Status == RoomStatus.Closed)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.RoomClosed);
        }

        var role = await db.Participants
            .AsNoTracking()
            .Where(p => p.Id == participant.Id)
            .Select(p => (ParticipantRole?)p.Role)
            .FirstOrDefaultAsync(cancellationToken);
        if (role is not { } current || !RoomPermissions.CanManageStories(current))
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.NotFacilitator);
        }

        var existing = await db.Stories
            .AsNoTracking()
            .Where(s => s.RoomId == room.Id && s.GitHubIssueId == issue.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return await DuplicateAsync(room.Id, existing, cancellationToken);
        }

        var all = await db.Stories.CountAsync(s => s.RoomId == room.Id, cancellationToken);
        if (all >= MaxStoriesPerRoom)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.StoryLimit);
        }

        var nextOrder = await db.Stories
            .Where(s => s.RoomId == room.Id)
            .Select(s => (int?)s.SortOrder)
            .MaxAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var story = new Story
        {
            Id = Guid.CreateVersion7(),
            RoomId = room.Id,
            Title = Truncate(issue.Title),
            Status = StoryStatus.Pending,
            SortOrder = (nextOrder ?? 0) + 1,
            CurrentRound = 1,
            CreatedAt = now,
            Source = StorySource.GitHubIssue,
            ExternalKey = $"{issue.Owner}/{issue.Repo}#{issue.Number}",
            ExternalUrl = issue.HtmlUrl,
            GitHubIssueId = issue.Id,
            GitHubOwner = issue.Owner,
            GitHubRepo = issue.Repo,
            IssueNumber = issue.Number,
            IssueKind = issue.Kind,
            IssueState = issue.State,
            IssueEtag = issue.ETag,
            IssueUpdatedAt = issue.UpdatedAt,
            FetchedAt = now,
            FetchedByUserId = userId,
            FetchStatus = GitHubFetchStatus.Ok,
        };
        if (body.Html.Length > 0)
        {
            story.HasBody = true;
            story.BodyVersion = 1;
            story.BodyTruncated = body.Truncated;
            db.StoryBodies.Add(new StoryBody { StoryId = story.Id, Html = body.Html });
        }

        db.Stories.Add(story);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new GitHubStoryOutcome(
            GitHubStoryStatus.Changed,
            await rooms.BuildStoriesChangedAsync(tracked, cancellationToken),
            StoryId: story.Id,
            Key: story.ExternalKey,
            Title: story.Title);
    }

    /// <summary>
    /// Adds many links, one at a time and in the order given, so the stories land in the order they were pasted. Each
    /// link gets its own result; partial success is normal. A limit (ours or GitHub's), a missing GitHub setup or an
    /// outage stops the fetching and marks the links that were not tried, so one request cannot hammer GitHub.
    /// </summary>
    /// <param name="room">The room.</param>
    /// <param name="participant">Who is adding (must be the facilitator).</param>
    /// <param name="links">The links, in the order they should become stories.</param>
    /// <param name="cancellationToken">Stops the run; stories already added stay.</param>
    /// <param name="onAdded">Called after each story lands, so the room's list fills while the request is still running.</param>
    public async Task<GitHubBulkOutcome> AddManyAsync(
        Room room,
        Participant participant,
        IReadOnlyList<string> links,
        Func<StoriesChangedEvent, ValueTask> onAdded,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(onAdded);

        if (room.Status == RoomStatus.Closed)
        {
            return new GitHubBulkOutcome(GitHubStoryStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role) || participant.UserId is null)
        {
            return new GitHubBulkOutcome(GitHubStoryStatus.NotFacilitator);
        }

        var organization = github.Value.Organization;
        var results = new List<BulkLinkResult>(links.Count);
        var failures = new Dictionary<string, BulkLinkResult>(StringComparer.OrdinalIgnoreCase);
        StoriesChangedEvent? last = null;
        var added = 0;
        BulkLinkResult? stop = null;
        var unavailable = 0;

        foreach (var input in links)
        {
            var parsed = GitHubIssueLinkParser.Parse(input, organization, room.DefaultGitHubRepository);
            if (!parsed.IsValid)
            {
                results.Add(new BulkLinkResult(input, BulkLinkStatus.Invalid, parsed.Message(organization)));
                continue;
            }

            if (stop is not null)
            {
                results.Add(stop with { Input = input });
                continue;
            }

            // The same issue twice in one paste that already failed: say so without asking GitHub again.
            if (failures.TryGetValue(parsed.Key, out var failed))
            {
                results.Add(failed with { Input = input });
                continue;
            }

            var outcome = await AddAsync(room, participant, input, cancellationToken);
            var result = Describe(input, outcome);
            results.Add(result);
            switch (outcome.Status)
            {
                case GitHubStoryStatus.Changed:
                    added++;
                    last = outcome.Change;
                    unavailable = 0;
                    await onAdded(outcome.Change!);
                    break;
                case GitHubStoryStatus.NotOnGitHub or GitHubStoryStatus.Gone:
                    failures[parsed.Key] = result;
                    unavailable = 0;
                    break;
                case GitHubStoryStatus.Unavailable:
                    failures[parsed.Key] = result;
                    unavailable++;
                    if (unavailable >= 2)
                    {
                        stop = result with { Message = "Not tried: GitHub could not be reached just now. Try again in a moment." };
                    }

                    break;
                case GitHubStoryStatus.TooManyFetches:
                    stop = result;
                    break;
                case GitHubStoryStatus.GitHubRateLimited:
                    stop = result with { Message = "Not tried yet: " + result.Message };
                    break;
                case GitHubStoryStatus.Duplicate or GitHubStoryStatus.InvalidLink:
                    break;
                default:
                    // The room closed, the facilitator changed, the room is full or GitHub is not set up: nothing after this can work.
                    stop = result with { Message = "Not tried: " + result.Message };
                    break;
            }
        }

        return new GitHubBulkOutcome(GitHubStoryStatus.Changed, new BulkAddResponse(results, added, last));
    }

    private BulkLinkResult Describe(string input, GitHubStoryOutcome outcome)
    {
        switch (outcome.Status)
        {
            case GitHubStoryStatus.Changed:
                return new BulkLinkResult(
                    input, BulkLinkStatus.Added, StoryId: outcome.StoryId, Key: outcome.Key, Title: outcome.Title);
            case GitHubStoryStatus.Duplicate:
                return new BulkLinkResult(
                    input,
                    BulkLinkStatus.Duplicate,
                    string.Create(CultureInfo.InvariantCulture, $"Already in this room as story {outcome.Position}."),
                    outcome.StoryId,
                    outcome.Position);
            case GitHubStoryStatus.InvalidLink:
                return new BulkLinkResult(input, BulkLinkStatus.Invalid, outcome.Message);
            case GitHubStoryStatus.NotOnGitHub:
                return new BulkLinkResult(
                    input,
                    BulkLinkStatus.NotFound,
                    $"Not found, or the app is not installed on {outcome.Repository}. Ask an org owner to add the repository to the app's installation.");
            case GitHubStoryStatus.Gone:
                return new BulkLinkResult(input, BulkLinkStatus.Gone, "That issue was deleted on GitHub.");
            case GitHubStoryStatus.TooManyFetches:
                return new BulkLinkResult(
                    input,
                    BulkLinkStatus.RateLimited,
                    "Not tried yet: " + GitHubFetchLimiter.WaitAdvice(SecondsUntil(outcome.RetryAt)).Replace("Try again", "Try these again", StringComparison.Ordinal),
                    RetryAfterSeconds: SecondsUntil(outcome.RetryAt));
            case GitHubStoryStatus.GitHubRateLimited:
                return new BulkLinkResult(
                    input,
                    BulkLinkStatus.RateLimited,
                    "GitHub's rate limit for this app is used up for now.",
                    RetryAfterSeconds: SecondsUntil(outcome.RetryAt));
            case GitHubStoryStatus.StoryLimit:
                return new BulkLinkResult(
                    input,
                    BulkLinkStatus.Error,
                    string.Create(CultureInfo.InvariantCulture, $"A room holds at most {MaxStoriesPerRoom} stories."));
            case GitHubStoryStatus.NotConfigured:
                return new BulkLinkResult(
                    input,
                    BulkLinkStatus.Error,
                    $"This server is not connected to GitHub as an app for {github.Value.Organization}.");
            case GitHubStoryStatus.Unavailable:
                return new BulkLinkResult(input, BulkLinkStatus.Error, "Could not reach GitHub just now.");
            case GitHubStoryStatus.RoomClosed:
                return new BulkLinkResult(input, BulkLinkStatus.Error, "The room was closed.");
            case GitHubStoryStatus.NotFacilitator:
                return new BulkLinkResult(input, BulkLinkStatus.Error, "You are no longer the facilitator.");
            default:
                return new BulkLinkResult(input, BulkLinkStatus.Error, "Something went wrong.");
        }
    }

    private int? SecondsUntil(DateTimeOffset? at) =>
        at is { } when ? (int)Math.Clamp(Math.Ceiling((when - clock.GetUtcNow()).TotalSeconds), 1, 3600) : 60;

    /// <summary>The facilitator sets (or clears) the repository that <c>#123</c> means in this room.</summary>
    public async Task<GitHubDefaultRepositoryOutcome> ChangeDefaultRepositoryAsync(
        Room room,
        Participant participant,
        string? repository,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new GitHubDefaultRepositoryOutcome(GitHubDefaultRepositoryStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role))
        {
            return new GitHubDefaultRepositoryOutcome(GitHubDefaultRepositoryStatus.NotFacilitator);
        }

        string? canonical = null;
        if (!string.IsNullOrWhiteSpace(repository))
        {
            var (parsed, message) = GitHubIssueLinkParser.ParseRepository(repository, github.Value.Organization);
            if (parsed is null)
            {
                return new GitHubDefaultRepositoryOutcome(GitHubDefaultRepositoryStatus.Invalid, Message: message);
            }

            canonical = parsed;
        }

        var tracked = await db.Rooms.SingleAsync(r => r.Id == room.Id, cancellationToken);
        if (tracked.Status == RoomStatus.Closed)
        {
            return new GitHubDefaultRepositoryOutcome(GitHubDefaultRepositoryStatus.RoomClosed);
        }

        tracked.DefaultGitHubRepository = canonical;
        await db.SaveChangesAsync(cancellationToken);
        return new GitHubDefaultRepositoryOutcome(GitHubDefaultRepositoryStatus.Changed, canonical);
    }

    /// <summary>Facilitator's Refresh button: always checks GitHub, and always tells the room when it did.</summary>
    public async Task<GitHubStoryOutcome> RefreshAsync(
        Room room,
        Participant participant,
        Guid storyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role) || participant.UserId is not Guid userId)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.NotFacilitator);
        }

        return await RefreshCoreAsync(room, storyId, userId, explicitRequest: true, cancellationToken);
    }

    /// <summary>
    /// After the facilitator selects a story: if it came from GitHub and the stored copy is more than five minutes
    /// old, check it. Best effort and quiet: the room is told only when something changed. Null when nothing was done.
    /// </summary>
    public async Task<GitHubStoryOutcome?> RefreshIfStaleAsync(
        Room room,
        Participant participant,
        Guid storyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (participant.UserId is not Guid userId || !RoomPermissions.CanManageStories(participant.Role))
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var stale = await db.Stories
            .AsNoTracking()
            .AnyAsync(
                s => s.Id == storyId
                    && s.RoomId == room.Id
                    && s.Source == StorySource.GitHubIssue
                    && (s.FetchedAt == null || s.FetchedAt < now - StaleAfter),
                cancellationToken);
        if (!stale || !limiter.TryClaimAutomaticRefresh(storyId))
        {
            return null;
        }

        var outcome = await RefreshCoreAsync(room, storyId, userId, explicitRequest: false, cancellationToken);
        return outcome.Change is null ? null : outcome;
    }

    private async Task<GitHubStoryOutcome> RefreshCoreAsync(
        Room room,
        Guid storyId,
        Guid userId,
        bool explicitRequest,
        CancellationToken cancellationToken)
    {
        var stored = await db.Stories
            .AsNoTracking()
            .Where(s => s.Id == storyId && s.RoomId == room.Id)
            .Select(s => new
            {
                s.Source,
                s.GitHubOwner,
                s.GitHubRepo,
                s.IssueNumber,
                s.IssueEtag,
                s.FetchStatus,
                s.HasBody,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (stored is null)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.StoryNotFound);
        }

        if (stored.Source != StorySource.GitHubIssue
            || stored.GitHubOwner is not { } owner
            || stored.GitHubRepo is not { } repo
            || stored.IssueNumber is not { } number)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.NotGitHubStory);
        }

        if (limiter.TryAcquire(userId) is { } wait)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.TooManyFetches, RetryAt: clock.GetUtcNow() + wait);
        }

        // A conditional request: when nothing changed GitHub answers 304, which does not count against the rate limit.
        var etag = stored.FetchStatus == GitHubFetchStatus.Ok ? stored.IssueEtag : null;
        var result = await reader.ReadAsync(owner, repo, number, etag, cancellationToken);
        var key = $"{owner}/{repo}#{number}";

        var body = result.Outcome == GitHubOutcome.Ok && result.Issue is { } fetched
            ? IssueHtmlSanitizer.Sanitize(fetched.BodyHtml, fetched.HtmlUrl)
            : null;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var story = await StoryRowLock.ByIdAsync(db, room.Id, storyId, cancellationToken);
        if (story is null)
        {
            return new GitHubStoryOutcome(GitHubStoryStatus.StoryNotFound);
        }

        var now = clock.GetUtcNow();
        var changed = false;
        GitHubStoryOutcome? failure = null;
        switch (result.Outcome)
        {
            case GitHubOutcome.NotModified:
                story.FetchedAt = now;
                story.FetchStatus = GitHubFetchStatus.Ok;
                break;
            case GitHubOutcome.Ok:
                var applied = await ApplyAsync(story, result.Issue!, body!, now, cancellationToken);
                if (applied.Duplicate is { } twin)
                {
                    return await DuplicateAsync(room.Id, twin, cancellationToken);
                }

                changed = applied.Changed;
                break;
            case GitHubOutcome.NotFound or GitHubOutcome.Forbidden:
                changed = await ClearBodyAsync(story, GitHubFetchStatus.NotFound, now, cancellationToken);
                failure = new GitHubStoryOutcome(GitHubStoryStatus.NotOnGitHub, Repository: $"{owner}/{repo}");
                break;
            case GitHubOutcome.Gone:
                changed = await ClearBodyAsync(story, GitHubFetchStatus.Gone, now, cancellationToken);
                failure = new GitHubStoryOutcome(GitHubStoryStatus.Gone);
                break;
            default:
                // Rate limit, outage, no token: keep what is stored, report it, and leave FetchedAt so it is tried again.
                failure = FailureFor(result, key) ?? new GitHubStoryOutcome(GitHubStoryStatus.Unavailable);
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The room is told when something changed, and always after an explicit Refresh so "updated just now" is true.
        var tell = changed || (explicitRequest && failure is null) || (explicitRequest && failure is { Status: GitHubStoryStatus.NotOnGitHub or GitHubStoryStatus.Gone });
        var change = tell ? await rooms.BuildStoriesChangedAsync(tracked, cancellationToken) : null;
        return failure is null
            ? new GitHubStoryOutcome(GitHubStoryStatus.Changed, change)
            : failure with { Change = change };
    }

    private async Task<(bool Changed, Story? Duplicate)> ApplyAsync(
        Story story,
        GitHubIssue issue,
        SanitizedBody body,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // A transferred issue gets a new id: follow it, unless the room already has that issue under another story.
        if (story.GitHubIssueId != issue.Id)
        {
            var twin = await db.Stories
                .AsNoTracking()
                .Where(s => s.RoomId == story.RoomId && s.GitHubIssueId == issue.Id && s.Id != story.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (twin is not null)
            {
                return (false, twin);
            }
        }

        var changed = false;
        var title = Truncate(issue.Title);
        var key = $"{issue.Owner}/{issue.Repo}#{issue.Number}";
        changed |= Set(story.Title, title, v => story.Title = v);
        changed |= Set(story.ExternalKey, key, v => story.ExternalKey = v);
        changed |= Set(story.ExternalUrl, issue.HtmlUrl, v => story.ExternalUrl = v);
        changed |= Set(story.GitHubOwner, issue.Owner, v => story.GitHubOwner = v);
        changed |= Set(story.GitHubRepo, issue.Repo, v => story.GitHubRepo = v);
        changed |= story.GitHubIssueId != issue.Id;
        changed |= story.IssueNumber != issue.Number;
        changed |= story.IssueState != issue.State;
        changed |= story.IssueKind != issue.Kind;
        changed |= story.FetchStatus != GitHubFetchStatus.Ok;

        var storedBody = await db.StoryBodies.FirstOrDefaultAsync(b => b.StoryId == story.Id, cancellationToken);
        var bodyChanged = (storedBody?.Html ?? string.Empty) != body.Html || story.BodyTruncated != body.Truncated;
        if (bodyChanged)
        {
            if (body.Html.Length == 0)
            {
                if (storedBody is not null)
                {
                    db.StoryBodies.Remove(storedBody);
                }
            }
            else if (storedBody is null)
            {
                db.StoryBodies.Add(new StoryBody { StoryId = story.Id, Html = body.Html });
            }
            else
            {
                storedBody.Html = body.Html;
            }

            story.HasBody = body.Html.Length > 0;
            story.BodyTruncated = body.Truncated;
            story.BodyVersion++;
            changed = true;
        }

        story.GitHubIssueId = issue.Id;
        story.IssueNumber = issue.Number;
        story.IssueState = issue.State;
        story.IssueKind = issue.Kind;
        story.IssueEtag = issue.ETag;
        story.IssueUpdatedAt = issue.UpdatedAt;
        story.FetchedAt = now;
        story.FetchStatus = GitHubFetchStatus.Ok;
        return (changed, null);
    }

    /// <summary>The issue vanished (not visible to the app, or deleted): drop the body, keep the title, remember why.</summary>
    private async Task<bool> ClearBodyAsync(
        Story story,
        GitHubFetchStatus status,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var changed = story.FetchStatus != status || story.HasBody;
        if (story.HasBody)
        {
            var stored = await db.StoryBodies.FirstOrDefaultAsync(b => b.StoryId == story.Id, cancellationToken);
            if (stored is not null)
            {
                db.StoryBodies.Remove(stored);
            }

            story.HasBody = false;
            story.BodyTruncated = false;
            story.BodyVersion++;
        }

        story.IssueEtag = null;
        story.FetchStatus = status;
        story.FetchedAt = now;
        return changed;
    }

    private static GitHubStoryOutcome? FailureFor(GitHubIssueResult result, string key) => result.Outcome switch
    {
        GitHubOutcome.Ok when result.Issue is not null => null,
        GitHubOutcome.NotFound or GitHubOutcome.Forbidden => new GitHubStoryOutcome(
            GitHubStoryStatus.NotOnGitHub,
            Repository: key[..key.IndexOf('#', StringComparison.Ordinal)]),
        GitHubOutcome.Gone => new GitHubStoryOutcome(GitHubStoryStatus.Gone),
        GitHubOutcome.RateLimited => new GitHubStoryOutcome(GitHubStoryStatus.GitHubRateLimited, RetryAt: result.RetryAt),
        GitHubOutcome.Misconfigured => new GitHubStoryOutcome(GitHubStoryStatus.NotConfigured),
        _ => new GitHubStoryOutcome(GitHubStoryStatus.Unavailable),
    };

    private async Task<Story?> FindByNameAsync(Guid roomId, GitHubIssueLink link, CancellationToken cancellationToken)
    {
        var candidates = await db.Stories
            .AsNoTracking()
            .Where(s => s.RoomId == roomId && s.Source == StorySource.GitHubIssue && s.IssueNumber == link.Number)
            .ToListAsync(cancellationToken);
        return candidates.FirstOrDefault(s =>
            string.Equals(s.GitHubOwner, link.Owner, StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.GitHubRepo, link.Repo, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<GitHubStoryOutcome> DuplicateAsync(Guid roomId, Story existing, CancellationToken cancellationToken)
    {
        var position = await db.Stories.CountAsync(
            s => s.RoomId == roomId && s.SortOrder <= existing.SortOrder, cancellationToken);
        return new GitHubStoryOutcome(GitHubStoryStatus.Duplicate, StoryId: existing.Id, Position: position);
    }

    private static bool Set(string? current, string value, Action<string> assign)
    {
        if (string.Equals(current, value, StringComparison.Ordinal))
        {
            return false;
        }

        assign(value);
        return true;
    }

    private static string Truncate(string title)
    {
        var trimmed = title.Trim();
        return trimmed.Length <= MaxTitleLength ? trimmed : trimmed[..(MaxTitleLength - 1)].TrimEnd() + "…";
    }
}
