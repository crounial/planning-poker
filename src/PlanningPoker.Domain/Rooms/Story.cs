namespace PlanningPoker.Domain.Rooms;

/// <summary>An item the room estimates.</summary>
public class Story
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public Room Room { get; set; } = null!;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? ExternalKey { get; set; }

    public string? ExternalUrl { get; set; }

    public int SortOrder { get; set; }

    public StoryStatus Status { get; set; } = StoryStatus.Pending;

    /// <summary>The agreed estimate as a card label (for example "5" or "XL").</summary>
    public string? FinalEstimate { get; set; }

    /// <summary>Voting round, starting at 1. A re-vote increments it.</summary>
    public int CurrentRound { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? EstimatedAt { get; set; }

    /// <summary>
    /// When the current voting round opened (UTC): the story was selected, a re-vote began, or the cards were cleared.
    /// Null for a story that is not being voted on, and for rounds that began before this was recorded.
    /// </summary>
    public DateTimeOffset? RoundStartedAt { get; set; }

    /// <summary>Where the story came from. A GitHub story keeps a copy of the issue (below) that Refresh updates.</summary>
    public StorySource Source { get; set; } = StorySource.Manual;

    /// <summary>GitHub's id of the issue or pull request: stable when the repository is renamed. Duplicate detection runs on it.</summary>
    public long? GitHubIssueId { get; set; }

    /// <summary>The repository's owner and name as of the last fetch. For display; a rename is picked up on refresh.</summary>
    public string? GitHubOwner { get; set; }

    public string? GitHubRepo { get; set; }

    public int? IssueNumber { get; set; }

    public IssueKind? IssueKind { get; set; }

    public IssueState? IssueState { get; set; }

    /// <summary>
    /// True when a sanitized issue body is stored in <see cref="Body"/>. The body lives in its own table, so listing and
    /// locking stories never reads up to 256 KB per row; it is loaded only by the body endpoint and by refresh.
    /// </summary>
    public bool HasBody { get; set; }

    public StoryBody? Body { get; set; }

    /// <summary>True when the body was cut to fit the cap.</summary>
    public bool BodyTruncated { get; set; }

    /// <summary>Goes up whenever the cached title, state or body changes, so a client knows when to fetch again.</summary>
    public int BodyVersion { get; set; }

    /// <summary>GitHub's ETag for the last answer, sent back as <c>If-None-Match</c> on refresh (a 304 costs no rate limit).</summary>
    public string? IssueEtag { get; set; }

    /// <summary>When GitHub last changed the issue (its <c>updated_at</c>).</summary>
    public DateTimeOffset? IssueUpdatedAt { get; set; }

    /// <summary>When the app last asked GitHub about this issue and got an answer.</summary>
    public DateTimeOffset? FetchedAt { get; set; }

    /// <summary>The user who pressed Add or Refresh last (audit only).</summary>
    public Guid? FetchedByUserId { get; set; }

    public GitHubFetchStatus? FetchStatus { get; set; }

    public ICollection<Vote> Votes { get; } = [];
}
