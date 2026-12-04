using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

/// <summary>
/// Takes a SQL Server row lock on a story so vote, reveal, re-vote and a deck change cannot race each other.
/// Call these only inside a transaction; the lock lasts until that transaction ends.
/// </summary>
internal static class StoryRowLock
{
    public static async Task<Story?> VotingAsync(PlanningPokerDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var stories = await db.Stories
            .FromSql($"""
                SELECT TOP (1) * FROM Stories WITH (UPDLOCK, ROWLOCK)
                WHERE RoomId = {roomId} AND Status = 'Voting'
                ORDER BY SortOrder
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);
        return stories.FirstOrDefault();
    }

    public static async Task<Story?> LastRevealedAsync(PlanningPokerDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var stories = await db.Stories
            .FromSql($"""
                SELECT TOP (1) * FROM Stories WITH (UPDLOCK, ROWLOCK)
                WHERE RoomId = {roomId} AND Status = 'Revealed'
                ORDER BY SortOrder DESC, CreatedAt DESC
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);
        return stories.FirstOrDefault();
    }
}
