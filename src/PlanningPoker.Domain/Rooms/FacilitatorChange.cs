namespace PlanningPoker.Domain.Rooms;

/// <summary>How the facilitator role came to its holder.</summary>
public enum FacilitatorChangeKind
{
    /// <summary>The room's creator, when the room was made.</summary>
    Created,

    /// <summary>The previous facilitator handed the role to someone who is online.</summary>
    Assigned,

    /// <summary>Someone took the role themselves, without the previous facilitator doing anything.</summary>
    TookOver,
}

/// <summary>
/// One entry of a room's facilitator history. Rows are only ever added. The participant ids are plain values (no
/// foreign keys) so the log stays whatever happens to the participants it names.
/// </summary>
public class FacilitatorChange
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public Room Room { get; set; } = null!;

    public FacilitatorChangeKind Kind { get; set; }

    /// <summary>The facilitator before this change. Null for <see cref="FacilitatorChangeKind.Created"/>.</summary>
    public Guid? FromParticipantId { get; set; }

    /// <summary>The facilitator after this change.</summary>
    public Guid ToParticipantId { get; set; }

    /// <summary>Who made the change: the new facilitator for a take-over, the old one for an assignment.</summary>
    public Guid ByParticipantId { get; set; }

    public DateTimeOffset At { get; set; }
}
