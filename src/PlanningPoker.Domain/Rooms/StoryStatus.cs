namespace PlanningPoker.Domain.Rooms;

/// <summary>Where a story is in the estimation loop.</summary>
public enum StoryStatus
{
    Pending,
    Voting,
    Revealed,
    Skipped,
}
