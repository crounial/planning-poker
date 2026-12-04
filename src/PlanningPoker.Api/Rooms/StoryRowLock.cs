using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

/// <summary>
/// Takes a SQL Server row lock on the room and its current story so vote, reveal, re-vote, a deck
/// change, and story-list edits cannot race each other. Call these only inside a transaction; the
/// lock lasts until that transaction ends.
/// </summary>
internal static class StoryRowLock
{
    public static async Task<Room> RoomAsync(
        PlanningPokerDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rooms = await db.Rooms
            .FromSql($"""
                SELECT * FROM Rooms WITH (UPDLOCK, ROWLOCK)
                WHERE Id = {roomId}
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);
        return rooms.Single();
    }

    /// <summary>The room's selected story, locked, or null when none is selected.</summary>
    public static async Task<Story?> CurrentAsync(
        PlanningPokerDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var room = await RoomAsync(db, roomId, cancellationToken);
        if (room.CurrentStoryId is not Guid storyId)
        {
            return null;
        }

        var stories = await db.Stories
            .FromSql($"""
                SELECT * FROM Stories WITH (UPDLOCK, ROWLOCK)
                WHERE Id = {storyId} AND RoomId = {roomId}
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);
        return stories.FirstOrDefault();
    }

    public static async Task<Story?> VotingAsync(
        PlanningPokerDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        var story = await CurrentAsync(db, roomId, cancellationToken);
        return story is { Status: StoryStatus.Voting } ? story : null;
    }

    /// <summary>Locks a specific story in the room (for select, skip, or edit).</summary>
    public static async Task<Story?> ByIdAsync(
        PlanningPokerDbContext db, Guid roomId, Guid storyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var stories = await db.Stories
            .FromSql($"""
                SELECT * FROM Stories WITH (UPDLOCK, ROWLOCK)
                WHERE Id = {storyId} AND RoomId = {roomId}
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);
        return stories.FirstOrDefault();
    }
}
