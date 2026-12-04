namespace PlanningPoker.Domain.Rooms;

/// <summary>A person in a room. Identified by display name only; there are no user accounts in v1.</summary>
public class Participant
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public Room Room { get; set; } = null!;

    public string DisplayName { get; set; } = string.Empty;

    public ParticipantRole Role { get; set; }

    /// <summary>
    /// Lower-case hex SHA-256 of this participant's secret token (see <see cref="ParticipantToken"/>).
    /// The token itself is never stored. The Facilitator-role participant's token is the facilitator token.
    /// </summary>
    public string TokenHash { get; set; } = string.Empty;

    public bool IsConnected { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public DateTimeOffset JoinedAt { get; set; }

    public DateTimeOffset? LeftAt { get; set; }

    public ICollection<Vote> Votes { get; } = [];
}
