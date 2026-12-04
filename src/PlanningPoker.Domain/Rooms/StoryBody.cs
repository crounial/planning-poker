namespace PlanningPoker.Domain.Rooms;

/// <summary>The sanitized body of a GitHub issue, kept apart from the story so the big text is read only when needed.</summary>
public class StoryBody
{
    public Guid StoryId { get; set; }

    public Story Story { get; set; } = null!;

    /// <summary>GitHub's rendering, sanitized and capped at 256 KB. Never part of a snapshot, a hub message, or an export.</summary>
    public string Html { get; set; } = string.Empty;
}
