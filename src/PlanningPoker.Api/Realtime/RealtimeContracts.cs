using PlanningPoker.Api.Rooms;

namespace PlanningPoker.Api.Realtime;

/// <summary>
/// Messages the server pushes to browsers connected to <c>/hubs/room</c>. The method names are the SignalR
/// event names; the TypeScript and .NET clients match them case-insensitively (<c>snapshot</c>,
/// <c>participantJoined</c>, <c>presenceChanged</c>, <c>voteCast</c>, <c>revealed</c>, <c>roundReset</c>, <c>deckChanged</c>, <c>gitHubRepositoryChanged</c>, <c>storiesChanged</c>, <c>timerChanged</c>, <c>timerExpired</c>, <c>roomClosed</c>, <c>facilitatorChanged</c>, <c>accessRevoked</c>).
/// </summary>
public interface IRoomClient
{
    /// <summary>The current room state for this participant. Sent to a connection when it connects or reconnects.</summary>
    Task Snapshot(RoomSnapshot snapshot);

    /// <summary>Someone joined the room (they are not connected yet; a presence change follows when they are).</summary>
    Task ParticipantJoined(ParticipantInfo participant);

    /// <summary>A participant's first connection opened (online) or their last one closed (offline).</summary>
    Task PresenceChanged(PresenceChange change);

    /// <summary>Someone cast or changed a vote. Says who, never which card.</summary>
    Task VoteCast(VoteCastEvent vote);

    /// <summary>The facilitator revealed the round: every card and the statistics, the same for everyone.</summary>
    Task Revealed(RevealedResult result);

    /// <summary>The facilitator started a new voting round on the same story. Previous rounds are kept.</summary>
    Task RoundReset(RoundReset reset);

    /// <summary>The facilitator changed the room's card deck.</summary>
    Task DeckChanged(DeckChangedEvent change);

    /// <summary>The facilitator set or cleared the room's default GitHub repository (what <c>#123</c> means).</summary>
    Task GitHubRepositoryChanged(GitHubRepositoryChangedEvent change);

    /// <summary>The backlog or the current story changed (add, edit, reorder, skip, or select).</summary>
    Task StoriesChanged(StoriesChangedEvent change);

    /// <summary>The countdown started, paused, resumed, or reset.</summary>
    Task TimerChanged(TimerChangedEvent change);

    /// <summary>The countdown reached zero. The room is notified; the cards are not revealed.</summary>
    Task TimerExpired(TimerChangedEvent change);

    /// <summary>The facilitator closed the room. History and exports stay available.</summary>
    Task RoomClosed(RoomClosedEvent change);

    /// <summary>The facilitator role moved (someone took it, or it was handed over). Roles in the room change with it.</summary>
    Task FacilitatorChanged(FacilitatorChangedEvent change);

    /// <summary>
    /// This person is no longer a member of the organization. Sent to their connections, which are closed right after.
    /// </summary>
    Task AccessRevoked();
}

/// <param name="ParticipantId">The participant whose presence changed.</param>
/// <param name="IsConnected">True when at least one browser tab of that participant is connected.</param>
/// <param name="At">When the change happened (UTC).</param>
public sealed record PresenceChange(Guid ParticipantId, bool IsConnected, DateTimeOffset At);

/// <summary>SignalR group names. One group per room, keyed by the room's id (never by the guessable code).</summary>
internal static class RoomGroups
{
    public static string Name(Guid roomId) => $"room:{roomId:N}";
}
