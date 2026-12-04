namespace PlanningPoker.Domain.Rooms;

/// <summary>Whether a room accepts new activity. Closed rooms are kept; nothing expires them.</summary>
public enum RoomStatus
{
    Open,
    Closed,
}
