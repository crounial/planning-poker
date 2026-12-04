namespace PlanningPoker.Domain.Rooms;

/// <summary>The room's countdown. Expiry notifies the room; it does not reveal the cards.</summary>
public enum TimerStatus
{
    Idle,
    Running,
    Paused,
    Expired,
}
