namespace PlanningPoker.Domain.Rooms;

/// <summary>A planning poker room. Timestamps are UTC.</summary>
public class Room
{
    public Guid Id { get; set; }

    /// <summary>Short, unique, human-shareable code.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? PassphraseHash { get; set; }

    public DeckKind DeckKind { get; set; }

    /// <summary>JSON describing the cards when <see cref="DeckKind"/> is <see cref="Rooms.DeckKind.Custom"/>.</summary>
    public string? CustomDeckJson { get; set; }

    /// <summary>
    /// Who created the room. Informational only (it is never an authority: the facilitator is whoever holds the role
    /// now). Null for rooms from before sign-in with GitHub, which are archived.
    /// </summary>
    public Guid? CreatedByUserId { get; set; }

    /// <summary>True for a room created before sign-in with GitHub. Nobody can join or act in it any more.</summary>
    public bool IsArchived => CreatedByUserId is null;

    /// <summary>Null until the first join completes.</summary>
    public Guid? FacilitatorParticipantId { get; set; }

    public int TimerSecondsDefault { get; set; }

    /// <summary>The current countdown. Defaults to <see cref="Rooms.TimerStatus.Idle"/>.</summary>
    public TimerStatus TimerStatus { get; set; } = TimerStatus.Idle;

    /// <summary>Length of the current (or last) countdown, in seconds.</summary>
    public int TimerDurationSeconds { get; set; }

    /// <summary>When a running countdown will end (UTC).</summary>
    public DateTimeOffset? TimerEndsAt { get; set; }

    /// <summary>Seconds left when the countdown is paused.</summary>
    public int? TimerRemainingSeconds { get; set; }

    /// <summary>
    /// The GitHub repository (<c>owner/repo</c>) that <c>#123</c> means when a facilitator adds stories. Null when none
    /// is set. The owner is always the configured organization.
    /// </summary>
    public string? DefaultGitHubRepository { get; set; }

    public RoomStatus Status { get; set; } = RoomStatus.Open;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>The story the board is on, or null when none is selected.</summary>
    public Guid? CurrentStoryId { get; set; }

    public Story? CurrentStory { get; set; }

    public ICollection<Participant> Participants { get; } = [];

    public ICollection<Story> Stories { get; } = [];
}
