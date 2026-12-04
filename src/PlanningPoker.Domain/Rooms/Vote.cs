namespace PlanningPoker.Domain.Rooms;

/// <summary>
/// One participant's card for one story in one round.
/// (<see cref="StoryId"/>, <see cref="ParticipantId"/>, <see cref="Round"/>) is unique.
/// </summary>
public class Vote
{
    public Guid Id { get; set; }

    public Guid StoryId { get; set; }

    public Story Story { get; set; } = null!;

    public Guid ParticipantId { get; set; }

    public Participant Participant { get; set; } = null!;

    public int Round { get; set; } = 1;

    public string CardLabel { get; set; } = string.Empty;

    /// <summary>Numeric value of the card; null for non-numeric cards such as "?" or "XL".</summary>
    public decimal? NumericValue { get; set; }

    public DateTimeOffset SubmittedAt { get; set; }
}
