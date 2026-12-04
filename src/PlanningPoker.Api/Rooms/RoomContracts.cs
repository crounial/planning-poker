using PlanningPoker.Domain.Rooms;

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

public sealed record RoomSnapshot(
    RoomInfo Room,
    YouInfo You,
    IReadOnlyList<ParticipantInfo> Participants,
    IReadOnlyList<StoryInfo> Stories);

public sealed record RoomInfo(
    string Code,
    string Name,
    DeckKind DeckKind,
    IReadOnlyList<string>? CustomDeck,
    int TimerSecondsDefault,
    RoomStatus Status,
    bool HasPassphrase,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt);

public sealed record YouInfo(Guid ParticipantId, string DisplayName, ParticipantRole Role);

public sealed record ParticipantInfo(
    Guid Id,
    string DisplayName,
    ParticipantRole Role,
    bool IsConnected,
    DateTimeOffset JoinedAt);

public sealed record StoryInfo(Guid Id, string Title, StoryStatus Status, int SortOrder, int CurrentRound);
