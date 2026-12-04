using PlanningPoker.Domain.Users;

namespace PlanningPoker.Domain.Rooms;

/// <summary>
/// A person in a room: one signed-in user (see <see cref="UserId"/>) in one room. The display name is a snapshot
/// taken when they joined (and refreshed when they rejoin), so history keeps reading the same after a rename.
/// A participant with no user belongs to a room from before sign-in with GitHub; nobody can act as them.
/// </summary>
public class Participant
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public Room Room { get; set; } = null!;

    public string DisplayName { get; set; } = string.Empty;

    public ParticipantRole Role { get; set; }

    /// <summary>The signed-in person this participant is. Null only for rooms from before sign-in with GitHub.</summary>
    public Guid? UserId { get; set; }

    public User? User { get; set; }

    public bool IsConnected { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public DateTimeOffset JoinedAt { get; set; }

    public DateTimeOffset? LeftAt { get; set; }

    public ICollection<Vote> Votes { get; } = [];
}
