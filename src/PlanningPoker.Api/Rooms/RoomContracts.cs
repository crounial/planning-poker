using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;

namespace PlanningPoker.Api.Rooms;

/// <summary>Body of <c>POST /api/rooms</c>.</summary>
/// <param name="Name">Room name, 1 to 100 characters.</param>
/// <param name="DisplayName">The facilitator's display name, 1 to 50 characters.</param>
/// <param name="DeckKind">Fibonacci (default), TShirt, or Custom.</param>
/// <param name="CustomDeck">2 to 20 distinct card labels. Required for Custom, not allowed otherwise.</param>
/// <param name="Passphrase">Optional join passphrase, 4 to 100 characters.</param>
/// <param name="TimerSecondsDefault">Default round timer in seconds, 0 (off) to 3600.</param>
public sealed record CreateRoomRequest(
    string? Name,
    string? DisplayName,
    DeckKind? DeckKind,
    IReadOnlyList<string>? CustomDeck,
    string? Passphrase,
    int? TimerSecondsDefault);

/// <summary>Body of <c>POST /api/rooms/{code}/join</c>.</summary>
/// <param name="DisplayName">1 to 50 characters; unique within the room (case-insensitive).</param>
/// <param name="Role">Voter (default) or Observer.</param>
/// <param name="Passphrase">Required when the room has a passphrase.</param>
public sealed record JoinRoomRequest(string? DisplayName, ParticipantRole? Role, string? Passphrase);

/// <summary>
/// Returned once when a room is created or joined. <see cref="Token"/> is also set as an HTTP-only cookie;
/// it is shown here so it can be saved and later sent as <c>Authorization: Bearer</c>. It is not stored in
/// readable form and cannot be shown again.
/// </summary>
public sealed record ParticipantSessionResponse(
    string Code,
    Guid ParticipantId,
    string DisplayName,
    ParticipantRole Role,
    string Token);

/// <summary>
/// Everything one participant needs to draw the room. While a round is being voted on, other people's cards are
/// not in here (only <see cref="ParticipantInfo.HasVoted"/>); the caller's own card is in <see cref="YouInfo.Vote"/>.
/// <see cref="Result"/> appears once the current story is revealed. <see cref="Timer"/> is the room countdown.
/// </summary>
/// <param name="Room"></param>
/// <param name="You"></param>
/// <param name="Participants"></param>
/// <param name="Stories"></param>
/// <param name="CurrentStoryId">The story being estimated, or null when there is none.</param>
/// <param name="Result"></param>
/// <param name="Timer">The current countdown, including remaining seconds and (when running) when it ends.</param>
public sealed record RoomSnapshot(
    RoomInfo Room,
    YouInfo You,
    IReadOnlyList<ParticipantInfo> Participants,
    IReadOnlyList<StoryInfo> Stories,
    Guid? CurrentStoryId,
    RevealedResult? Result,
    TimerInfo Timer);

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
    IReadOnlyList<string> Cards);

/// <param name="ParticipantId"></param>
/// <param name="DisplayName"></param>
/// <param name="Role"></param>
/// <param name="Vote">This participant's own card for the current round, or null if they have not voted.</param>
public sealed record YouInfo(Guid ParticipantId, string DisplayName, ParticipantRole Role, string? Vote);

/// <param name="Id"></param>
/// <param name="DisplayName"></param>
/// <param name="Role"></param>
/// <param name="IsConnected"></param>
/// <param name="JoinedAt"></param>
/// <param name="HasVoted">Whether this participant has a card in for the current round (never which card).</param>
public sealed record ParticipantInfo(
    Guid Id,
    string DisplayName,
    ParticipantRole Role,
    bool IsConnected,
    DateTimeOffset JoinedAt,
    bool HasVoted);

/// <param name="Id"></param>
/// <param name="Title"></param>
/// <param name="Description"></param>
/// <param name="Status"></param>
/// <param name="SortOrder"></param>
/// <param name="CurrentRound"></param>
/// <param name="FinalEstimate">Kept after a reveal when the room agreed on a numeric card.</param>
public sealed record StoryInfo(
    Guid Id,
    string Title,
    string? Description,
    StoryStatus Status,
    int SortOrder,
    int CurrentRound,
    string? FinalEstimate);

/// <summary>Body of <c>POST /api/rooms/{code}/stories</c> and <c>PATCH /api/rooms/{code}/stories/{id}</c>.</summary>
/// <param name="Title">Required, 1 to 200 characters after trimming.</param>
/// <param name="Description">Optional, at most 4000 characters. Empty or omitted on add leaves it unset; on edit, empty or null clears it.</param>
public sealed record StoryDraftRequest(string? Title, string? Description);

/// <summary>Body of <c>PUT /api/rooms/{code}/stories/order</c>.</summary>
/// <param name="StoryIds">Every story in the room, once each, in the new display order.</param>
public sealed record ReorderStoriesRequest(IReadOnlyList<Guid>? StoryIds);

/// <summary>Pushed (and returned) when the backlog or the current story changes.</summary>
public sealed record StoriesChangedEvent(
    IReadOnlyList<StoryInfo> Stories,
    Guid? CurrentStoryId,
    RevealedResult? Result);

/// <summary>Body of <c>POST /api/rooms/{code}/votes</c>.</summary>
/// <param name="Card">A card label from the room's deck. Voting again replaces the earlier card until the reveal.</param>
public sealed record CastVoteRequest(string? Card);

/// <summary>Pushed to the room when someone votes. It says who, never which card.</summary>
public sealed record VoteCastEvent(Guid ParticipantId, Guid StoryId, int Round);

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

/// <summary>Pushed (and returned) when the facilitator starts a new round on the same story.</summary>
public sealed record RoundReset(Guid StoryId, int Round);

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
public sealed record RoomHistory(HistoryRoomInfo Room, IReadOnlyList<HistoryStory> Stories);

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
    IReadOnlyList<HistoryRound> Rounds);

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
public sealed record HistoryVote(
    Guid ParticipantId,
    string DisplayName,
    ParticipantRole Role,
    string? Card,
    DateTimeOffset SubmittedAt);
