namespace PlanningPoker.Domain.Rooms;

/// <summary>
/// What each role may do. The API enforces these; the UI hides the matching controls so a person is not
/// offered an action that would be refused.
/// </summary>
public static class RoomPermissions
{
    /// <summary>Facilitators and voters may cast a card; observers watch only.</summary>
    public static bool CanVote(ParticipantRole role) => role is not ParticipantRole.Observer;

    /// <summary>Only the facilitator reveals a round, starts a re-vote, or changes the deck.</summary>
    public static bool CanReveal(ParticipantRole role) => role is ParticipantRole.Facilitator;

    public static bool CanRevote(ParticipantRole role) => role is ParticipantRole.Facilitator;

    /// <summary>Only the facilitator wipes the cards of a round that is still hidden.</summary>
    public static bool CanClearVotes(ParticipantRole role) => role is ParticipantRole.Facilitator;

    public static bool CanChangeDeck(ParticipantRole role) => role is ParticipantRole.Facilitator;

    /// <summary>Only the facilitator adds, edits, reorders, skips, selects, or deletes stories.</summary>
    public static bool CanManageStories(ParticipantRole role) => role is ParticipantRole.Facilitator;

    /// <summary>Only the facilitator starts, pauses, or resets the room countdown.</summary>
    public static bool CanControlTimer(ParticipantRole role) => role is ParticipantRole.Facilitator;

    /// <summary>Only the facilitator downloads a CSV or JSON export of the room.</summary>
    public static bool CanExport(ParticipantRole role) => role is ParticipantRole.Facilitator;

    /// <summary>Only the facilitator closes the room. History and exports remain available afterwards.</summary>
    public static bool CanClose(ParticipantRole role) => role is ParticipantRole.Facilitator;
}

