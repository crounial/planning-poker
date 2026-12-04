using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;

namespace PlanningPoker.Api.Rooms;

/// <summary>Body of <c>POST /api/rooms</c>.</summary>
/// <param name="Name">Room name, 1 to 100 characters.</param>
/// <param name="DeckKind">Fibonacci (default), TShirt, or Custom.</param>
/// <param name="CustomDeck">2 to 20 distinct card labels. Required for Custom, not allowed otherwise.</param>
/// <param name="Passphrase">Optional join passphrase, 4 to 100 characters.</param>
/// <param name="TimerSecondsDefault">Default round timer in seconds, 0 (off) to 3600.</param>
public sealed record CreateRoomRequest(
    string? Name,
    DeckKind? DeckKind,
    IReadOnlyList<string>? CustomDeck,
    string? Passphrase,
    int? TimerSecondsDefault);

/// <summary>Body of <c>POST /api/rooms/{code}/join</c>. The name and avatar come from the signed-in GitHub account.</summary>
/// <param name="Role">Voter (default) or Observer. Ignored when the person is already in the room (they keep their role).</param>
/// <param name="Passphrase">Required when the room has a passphrase and the person is not in the room yet.</param>
public sealed record JoinRoomRequest(ParticipantRole? Role, string? Passphrase);

/// <summary>
/// Returned when a room is created (201), joined (201) or rejoined (200). Who you are comes from the sign-in
/// session; there is no token to keep.
/// </summary>
public sealed record ParticipantSessionResponse(
    string Code,
    Guid ParticipantId,
    string DisplayName,
    ParticipantRole Role);

/// <summary>Body of <c>POST /api/rooms/{code}/facilitator</c>.</summary>
/// <param name="ParticipantId">Omit (or send your own id) to take the facilitator role. Another participant's id hands it to them (current facilitator only; they must be online).</param>
public sealed record FacilitatorChangeRequest(Guid? ParticipantId);

/// <summary>One line of a room's facilitator history. Names are the participants' display names.</summary>
public sealed record FacilitatorActivityInfo(
    FacilitatorChangeKind Kind,
    DateTimeOffset At,
    Guid? FromParticipantId,
    string? FromName,
    Guid ToParticipantId,
    string ToName,
    Guid ByParticipantId,
    string ByName);

/// <summary>
/// Pushed to the room when the facilitator role moves. <see cref="Revision"/> counts the changes of this room (the
/// first facilitator is revision 1), so a client can tell an old message from a new one.
/// </summary>
public sealed record FacilitatorChangedEvent(int Revision, FacilitatorActivityInfo Change);

/// <summary>
/// Everything one participant needs to draw the room. While a round is being voted on, other people's cards are
/// not in here (only <see cref="ParticipantInfo.HasVoted"/>); the caller's own card is in <see cref="YouInfo.Vote"/>.
/// <see cref="Result"/> appears once the current story is revealed. <see cref="Timer"/> is the room countdown.
/// </summary>
/// <param name="Room"></param>
/// <param name="You"></param>
/// <param name="Participants"></param>
/// <param name="Stories">The stories still to do plus the one on the board (the Active tab), in display order. Finished ones are paged from <c>GET /api/rooms/{code}/stories</c>.</param>
/// <param name="StoryCounts">How many stories each tab holds.</param>
/// <param name="CurrentStoryId">The story being estimated, or null when there is none.</param>
/// <param name="Result"></param>
/// <param name="Timer">The current countdown, including remaining seconds and (when running) when it ends.</param>
/// <param name="FacilitatorActivity">The latest facilitator changes, newest first.</param>
/// <param name="FacilitatorRevision">How many facilitator changes this room has had (see <see cref="FacilitatorChangedEvent"/>).</param>
public sealed record RoomSnapshot(
    RoomInfo Room,
    YouInfo You,
    IReadOnlyList<ParticipantInfo> Participants,
    IReadOnlyList<StoryInfo> Stories,
    StoryCounts StoryCounts,
    Guid? CurrentStoryId,
    RevealedResult? Result,
    TimerInfo Timer,
    IReadOnlyList<FacilitatorActivityInfo> FacilitatorActivity,
    int FacilitatorRevision);

/// <param name="Code"></param>
/// <param name="Name"></param>
/// <param name="DeckKind"></param>
/// <param name="CustomDeck"></param>
/// <param name="TimerSecondsDefault"></param>
/// <param name="Status"></param>
/// <param name="HasPassphrase"></param>
/// <param name="CreatedAt"></param>
/// <param name="ClosedAt"></param>
/// <param name="Cards">The labels of the cards in this room's deck, in display order.</param>
/// <param name="DefaultGitHubRepository">The <c>owner/repo</c> that <c>#123</c> means when adding GitHub stories, or null.</param>
public sealed record RoomInfo(
    string Code,
    string Name,
    DeckKind DeckKind,
    IReadOnlyList<string>? CustomDeck,
    int TimerSecondsDefault,
    RoomStatus Status,
    bool HasPassphrase,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<string> Cards,
    string? DefaultGitHubRepository = null);

/// <param name="ParticipantId"></param>
/// <param name="DisplayName"></param>
/// <param name="Role"></param>
/// <param name="Vote">This participant's own card for the current round, or null if they have not voted.</param>
/// <param name="Login">The GitHub login, null for someone from before sign-in.</param>
/// <param name="AvatarUrl">The GitHub avatar, null for someone from before sign-in.</param>
public sealed record YouInfo(
    Guid ParticipantId,
    string DisplayName,
    ParticipantRole Role,
    string? Vote,
    string? Login = null,
    string? AvatarUrl = null);

/// <param name="Id"></param>
/// <param name="DisplayName"></param>
/// <param name="Role"></param>
/// <param name="IsConnected"></param>
/// <param name="JoinedAt"></param>
/// <param name="HasVoted">Whether this participant has a card in for the current round (never which card).</param>
/// <param name="VoteLatencySeconds">Whole seconds from the round opening to this person's current card (it moves if they change their card). Null when they have not voted or the round's start was not recorded. Never says which card.</param>
/// <param name="Login">The GitHub login, which tells two people with the same display name apart.</param>
/// <param name="AvatarUrl">The GitHub avatar picture URL.</param>
public sealed record ParticipantInfo(
    Guid Id,
    string DisplayName,
    ParticipantRole Role,
    bool IsConnected,
    DateTimeOffset JoinedAt,
    bool HasVoted,
    int? VoteLatencySeconds = null,
    string? Login = null,
    string? AvatarUrl = null);

/// <param name="Id"></param>
/// <param name="Title"></param>
/// <param name="Description"></param>
/// <param name="Status"></param>
/// <param name="SortOrder"></param>
/// <param name="CurrentRound"></param>
/// <param name="FinalEstimate">Kept after a reveal when the room agreed on a numeric card.</param>
/// <param name="VoteCount">Cards cast on this story across every round. A story with none can be deleted.</param>
/// <param name="RoundStartedAt">When the current round opened (UTC), for a story being voted on; otherwise null.</param>
/// <param name="Source">Manual, or GitHubIssue for a story made from an issue or pull request link.</param>
/// <param name="ExternalKey">For a GitHub story, <c>owner/repo#123</c>.</param>
/// <param name="ExternalUrl">For a GitHub story, GitHub's own address of the issue (always an https://github.com/ link).</param>
/// <param name="IssueState">For a GitHub story, Open or Closed as of the last fetch.</param>
/// <param name="IssueKind">For a GitHub story, Issue or PullRequest.</param>
/// <param name="HasBody">True when a description from GitHub is stored. The body itself is never in a snapshot or an event.</param>
/// <param name="BodyVersion">Changes whenever the stored body changes, so a client knows to load it again.</param>
/// <param name="BodyTruncated">True when the stored body was cut to fit the size cap.</param>
/// <param name="FetchStatus">Ok, NotFound (no longer visible to the app), Gone (deleted), or Error, as of the last fetch.</param>
/// <param name="FetchedAt">When the stored copy was last checked against GitHub.</param>
public sealed record StoryInfo(
    Guid Id,
    string Title,
    string? Description,
    StoryStatus Status,
    int SortOrder,
    int CurrentRound,
    string? FinalEstimate,
    int VoteCount = 0,
    DateTimeOffset? RoundStartedAt = null,
    StorySource Source = StorySource.Manual,
    string? ExternalKey = null,
    string? ExternalUrl = null,
    IssueState? IssueState = null,
    IssueKind? IssueKind = null,
    bool HasBody = false,
    int BodyVersion = 0,
    bool BodyTruncated = false,
    GitHubFetchStatus? FetchStatus = null,
    DateTimeOffset? FetchedAt = null);

/// <summary>How many stories each tab of the stories panel holds. Active plus Completed is All.</summary>
public sealed record StoryCounts(int Active, int Completed, int All);

/// <summary>One page of stories from <c>GET /api/rooms/{code}/stories</c>.</summary>
/// <param name="Items">The stories on this page, in display order.</param>
/// <param name="Total">How many stories the tab holds in all.</param>
/// <param name="Offset">Index of the first item in the tab's full list.</param>
/// <param name="Limit">The page size that was applied.</param>
/// <param name="Counts">Counts for every tab.</param>
public sealed record StoryPage(
    IReadOnlyList<StoryInfo> Items,
    int Total,
    int Offset,
    int Limit,
    StoryCounts Counts);

/// <summary>Body of <c>POST /api/rooms/{code}/stories/github</c>: one <c>link</c>, or up to 50 <c>links</c>, not both.</summary>
/// <param name="Link">A GitHub issue or pull request link, or <c>owner/repo#123</c> (or <c>#123</c> when the room has a default repository).</param>
/// <param name="Links">Bulk add: up to 50 of those, added one at a time in this order.</param>
public sealed record AddGitHubStoryRequest(string? Link, IReadOnlyList<string>? Links = null);

/// <summary>How one link of a bulk add ended.</summary>
public enum BulkLinkStatus
{
    /// <summary>The story was created.</summary>
    Added,

    /// <summary>That issue is already a story of this room (or appeared earlier in the same paste).</summary>
    Duplicate,

    /// <summary>Not a usable link (or not in the organization). Fix it before trying again.</summary>
    Invalid,

    /// <summary>GitHub does not know it, or the app is not installed on that repository.</summary>
    NotFound,

    /// <summary>The issue was deleted on GitHub.</summary>
    Gone,

    /// <summary>Our per-person limit or GitHub's own limit stopped this one (and the ones after it). Try again later.</summary>
    RateLimited,

    /// <summary>GitHub could not be reached, or the room could not take it. May work if tried again.</summary>
    Error,
}

/// <param name="Input">The link as it was sent.</param>
/// <param name="Status">How it ended.</param>
/// <param name="Message">Plain words for anything but Added.</param>
/// <param name="StoryId">The new story (Added) or the story it already is (Duplicate).</param>
/// <param name="Position">For a duplicate: which place that story holds in the room (1 is first).</param>
/// <param name="Key">For Added: <c>owner/repo#123</c>.</param>
/// <param name="Title">For Added: the issue's title.</param>
/// <param name="RetryAfterSeconds">For RateLimited: how long to wait.</param>
public sealed record BulkLinkResult(
    string Input,
    BulkLinkStatus Status,
    string? Message = null,
    Guid? StoryId = null,
    int? Position = null,
    string? Key = null,
    string? Title = null,
    int? RetryAfterSeconds = null);

/// <summary>The answer to a bulk add: one result per link, in the order they were sent.</summary>
/// <param name="Results"></param>
/// <param name="Added">How many stories were created.</param>
/// <param name="Change">The story list after the last story was added, or null when nothing was.</param>
public sealed record BulkAddResponse(IReadOnlyList<BulkLinkResult> Results, int Added, StoriesChangedEvent? Change);

/// <summary>Body of <c>PUT /api/rooms/{code}/github-repository</c>.</summary>
/// <param name="Repository"><c>owner/repo</c>, a github.com link to it, or just the repository's name; null or empty clears it.</param>
public sealed record ChangeGitHubRepositoryRequest(string? Repository);

/// <summary>Pushed (and returned) when the room's default repository changes.</summary>
public sealed record GitHubRepositoryChangedEvent(string? Repository);

/// <summary>Body of <c>POST /api/rooms/{code}/stories</c> and <c>PATCH /api/rooms/{code}/stories/{id}</c>.</summary>
/// <param name="Title">Required, 1 to 200 characters after trimming.</param>
/// <param name="Description">Optional, at most 4000 characters. Empty or omitted on add leaves it unset; on edit, empty or null clears it.</param>
public sealed record StoryDraftRequest(string? Title, string? Description);

/// <summary>Body of <c>PUT /api/rooms/{code}/stories/order</c>.</summary>
/// <param name="StoryIds">The stories to put in a new order, once each. They take over the places those stories already hold, so stories not listed (for example finished ones hidden by a tab) stay where they are.</param>
public sealed record ReorderStoriesRequest(IReadOnlyList<Guid>? StoryIds);

/// <summary>Pushed (and returned) when the backlog or the current story changes.</summary>
public sealed record StoriesChangedEvent(
    IReadOnlyList<StoryInfo> Stories,
    StoryCounts StoryCounts,
    Guid? CurrentStoryId,
    RevealedResult? Result);

/// <summary>Body of <c>POST /api/rooms/{code}/votes</c>.</summary>
/// <param name="Card">A card label from the room's deck. Voting again replaces the earlier card until the reveal.</param>
public sealed record CastVoteRequest(string? Card);

/// <summary>Pushed to the room when someone votes. It says who and how long they took, never which card.</summary>
public sealed record VoteCastEvent(Guid ParticipantId, Guid StoryId, int Round, int? VoteLatencySeconds = null);

/// <summary>The revealed round: every card, and the statistics.</summary>
public sealed record RevealedResult(
    Guid StoryId,
    int Round,
    IReadOnlyList<RevealedVote> Votes,
    VoteStats Stats,
    string? FinalEstimate);

public sealed record RevealedVote(Guid ParticipantId, string DisplayName, string Card);

/// <summary>Body of <c>PUT /api/rooms/{code}/deck</c>.</summary>
/// <param name="DeckKind">Fibonacci, TShirt, or Custom.</param>
/// <param name="CustomDeck">2 to 20 distinct card labels. Required for Custom, not allowed otherwise.</param>
public sealed record ChangeDeckRequest(DeckKind? DeckKind, IReadOnlyList<string>? CustomDeck);

/// <summary>
/// Pushed (and returned) when the facilitator starts a new round on the same story (Re-vote) or wipes the hidden
/// cards in place (Clear votes, which keeps the round number). Either way every card is gone and the round's clock restarts.
/// </summary>
public sealed record RoundReset(Guid StoryId, int Round, DateTimeOffset? RoundStartedAt = null);

/// <summary>Pushed (and returned) when the facilitator changes the room's deck.</summary>
public sealed record DeckChangedEvent(DeckKind DeckKind, IReadOnlyList<string>? CustomDeck, IReadOnlyList<string> Cards);

/// <summary>The room countdown, as of <see cref="ServerNow"/>.</summary>
/// <param name="Status">Idle, Running, Paused, or Expired.</param>
/// <param name="DurationSeconds">Length of the current (or last) countdown.</param>
/// <param name="RemainingSeconds">Seconds left (0 when expired; the default length when idle).</param>
/// <param name="EndsAt">When a running countdown will end (UTC). Null when it is not running.</param>
/// <param name="ServerNow">The server's clock at the moment this was built, so clients can align their countdown.</param>
public sealed record TimerInfo(
    TimerStatus Status,
    int DurationSeconds,
    int RemainingSeconds,
    DateTimeOffset? EndsAt,
    DateTimeOffset ServerNow);

/// <summary>Body of <c>POST /api/rooms/{code}/timer/start</c>. Omit <see cref="Seconds"/> to use the room default.</summary>
/// <param name="Seconds">1 to 3600. Required when the room default is 0 (off).</param>
public sealed record StartTimerRequest(int? Seconds);

/// <summary>Pushed (and returned) when the countdown starts, pauses, resumes, resets, or expires.</summary>
public sealed record TimerChangedEvent(TimerInfo Timer);

/// <summary>Pushed (and returned) when the facilitator closes the room. History and exports stay available.</summary>
public sealed record RoomClosedEvent(DateTimeOffset ClosedAt);

/// <summary>The room's stories and every voting round, for the history view and for export.</summary>
public sealed record RoomHistory(
    HistoryRoomInfo Room,
    IReadOnlyList<HistoryStory> Stories,
    IReadOnlyList<FacilitatorActivityInfo> FacilitatorChanges);

public sealed record HistoryRoomInfo(
    string Code,
    string Name,
    DeckKind DeckKind,
    IReadOnlyList<string>? CustomDeck,
    IReadOnlyList<string> Cards,
    RoomStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt);

/// <summary>One backlog item and every round that was voted (or the current open round).</summary>
/// <param name="Id"></param>
/// <param name="Title"></param>
/// <param name="Description"></param>
/// <param name="Status"></param>
/// <param name="SortOrder"></param>
/// <param name="CurrentRound"></param>
/// <param name="FinalEstimate">The current agreed estimate, if any (cleared after a re-vote until the next reveal).</param>
/// <param name="CreatedAt"></param>
/// <param name="EstimatedAt"></param>
/// <param name="Rounds"></param>
/// <param name="ExternalKey">For a GitHub story, <c>owner/repo#123</c>.</param>
/// <param name="ExternalUrl">For a GitHub story, the issue's own github.com address.</param>
public sealed record HistoryStory(
    Guid Id,
    string Title,
    string? Description,
    StoryStatus Status,
    int SortOrder,
    int CurrentRound,
    string? FinalEstimate,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EstimatedAt,
    IReadOnlyList<HistoryRound> Rounds,
    string? ExternalKey = null,
    string? ExternalUrl = null);

/// <summary>One voting round of a story, including re-votes.</summary>
/// <param name="Round"></param>
/// <param name="Revealed">True when this round's cards may be shown (it was revealed, or an earlier round before a re-vote).</param>
/// <param name="RevealedAt">When this round was revealed, if known. Earlier rounds may not have a stored time.</param>
/// <param name="FinalEstimate">The agreed numeric card for this round, if the votes were unanimous; otherwise null.</param>
/// <param name="Stats">Present only when <paramref name="Revealed"/> is true.</param>
/// <param name="Votes">Who voted. <see cref="HistoryVote.Card"/> is null until the round is revealed.</param>
public sealed record HistoryRound(
    int Round,
    bool Revealed,
    DateTimeOffset? RevealedAt,
    string? FinalEstimate,
    VoteStats? Stats,
    IReadOnlyList<HistoryVote> Votes);

/// <summary>One person's vote in a history round.</summary>
/// <param name="ParticipantId"></param>
/// <param name="DisplayName"></param>
/// <param name="Role"></param>
/// <param name="Card">The card they chose, or null while this round is still hidden.</param>
/// <param name="SubmittedAt"></param>
/// <param name="Login">The GitHub login, null for someone from before sign-in.</param>
public sealed record HistoryVote(
    Guid ParticipantId,
    string DisplayName,
    ParticipantRole Role,
    string? Card,
    DateTimeOffset SubmittedAt,
    string? Login = null);

/// <summary>
/// The stored description of one GitHub story, already sanitized (see <c>IssueHtmlSanitizer</c>). It is loaded on its own
/// (<c>GET /stories/{id}/body</c>) and never travels in a snapshot or an event.
/// </summary>
/// <param name="StoryId">The story.</param>
/// <param name="BodyVersion">The version of the body this is; the same number is the ETag.</param>
/// <param name="Html">Sanitized HTML (empty when the issue has no description, or it is gone).</param>
/// <param name="Truncated">True when the description was cut to fit the size limit.</param>
public sealed record StoryBodyResponse(Guid StoryId, int BodyVersion, string Html, bool Truncated);
