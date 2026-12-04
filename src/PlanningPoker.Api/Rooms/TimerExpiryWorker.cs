using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

/// <summary>
/// Turns running countdowns into <see cref="TimerStatus.Expired"/> when their end is reached, then notifies the
/// room. It never reveals the cards.
/// </summary>
internal sealed partial class TimerExpiryWorker(
    IServiceScopeFactory scopes,
    IHubContext<RoomHub, IRoomClient> hub,
    TimeProvider clock,
    ILogger<TimerExpiryWorker> logger) : BackgroundService
{
    private static readonly TimeSpan _period = TimeSpan.FromMilliseconds(250);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_period, clock);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ExpireDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogFailed(logger, ex);
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken))
            {
                break;
            }
        }
    }

    private async Task ExpireDueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlanningPokerDbContext>();
        var now = clock.GetUtcNow();
        var dueIds = await db.Rooms
            .AsNoTracking()
            .Where(r => r.TimerStatus == TimerStatus.Running && r.TimerEndsAt != null && r.TimerEndsAt <= now)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

        foreach (var roomId in dueIds)
        {
            await ExpireRoomAsync(db, roomId, cancellationToken);
        }
    }

    private async Task ExpireRoomAsync(
        PlanningPokerDbContext db,
        Guid roomId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var room = await StoryRowLock.RoomAsync(db, roomId, cancellationToken);
        var now = clock.GetUtcNow();
        if (!RoomTimer.ExpireIfDue(room, now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var change = new TimerChangedEvent(RoomService.DescribeTimer(room, now));
        await hub.Clients.Group(RoomGroups.Name(room.Id)).TimerExpired(change);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to expire due room timers.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
