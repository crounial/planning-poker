namespace PlanningPoker.Api.Rooms;

/// <summary>
/// The stories panel's tabs. Active is what is still to do (pending or voting) plus the story on the board;
/// Completed is what is finished (revealed or skipped) and not on the board; All is both.
/// </summary>
public enum StoryTab
{
    Active,
    Completed,
    All,
}
