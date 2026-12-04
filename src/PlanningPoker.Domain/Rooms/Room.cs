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

    /// <summary>Null until the first join completes.</summary>
    public Guid? FacilitatorParticipantId { get; set; }

    public int TimerSecondsDefault { get; set; }

    public RoomStatus Status { get; set; } = RoomStatus.Open;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public ICollection<Participant> Participants { get; } = [];

    public ICollection<Story> Stories { get; } = [];
}
