namespace PlanningPoker.Domain.Rooms;

/// <summary>An item the room estimates.</summary>
public class Story
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public Room Room { get; set; } = null!;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? ExternalKey { get; set; }

    public string? ExternalUrl { get; set; }

    public int SortOrder { get; set; }

    public StoryStatus Status { get; set; } = StoryStatus.Pending;

    /// <summary>The agreed estimate as a card label (for example "5" or "XL").</summary>
    public string? FinalEstimate { get; set; }

    /// <summary>Voting round, starting at 1. A re-vote increments it.</summary>
    public int CurrentRound { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? EstimatedAt { get; set; }

    public ICollection<Vote> Votes { get; } = [];
}
