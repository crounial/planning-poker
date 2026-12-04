using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

internal enum TimerCommandStatus
{
    Applied,
    NotFacilitator,
    RoomClosed,
    NotRunning,
    NeedsDuration,
}

internal sealed record TimerCommandOutcome(TimerCommandStatus Status, TimerInfo? Timer = null);

/// <summary>Starts, pauses, and resets the room countdown. Facilitator only. Expiry is handled by <see cref="TimerExpiryWorker"/>.</summary>
internal sealed class TimerService(PlanningPokerDbContext db, TimeProvider clock)
{
    public async Task<TimerCommandOutcome> StartAsync(
        Room room,
        Participant participant,
        int? seconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new TimerCommandOutcome(TimerCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanControlTimer(participant.Role))
        {
            return new TimerCommandOutcome(TimerCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var now = clock.GetUtcNow();
        RoomTimer.ExpireIfDue(tracked, now);

        if (tracked.TimerStatus != TimerStatus.Running)
        {
            if (tracked.TimerStatus == TimerStatus.Paused)
            {
                RoomTimer.Resume(tracked, now);
            }
            else
            {
                var duration = seconds ?? (tracked.TimerSecondsDefault > 0 ? tracked.TimerSecondsDefault : (int?)null);
                if (duration is null)
                {
                    return new TimerCommandOutcome(TimerCommandStatus.NeedsDuration);
                }

                RoomTimer.Start(tracked, duration.Value, now);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new TimerCommandOutcome(TimerCommandStatus.Applied, RoomService.DescribeTimer(tracked, clock.GetUtcNow()));
    }

    public async Task<TimerCommandOutcome> PauseAsync(
        Room room,
        Participant participant,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new TimerCommandOutcome(TimerCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanControlTimer(participant.Role))
        {
            return new TimerCommandOutcome(TimerCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var now = clock.GetUtcNow();
        if (!RoomTimer.Pause(tracked, now) && tracked.TimerStatus != TimerStatus.Paused)
        {
            return new TimerCommandOutcome(TimerCommandStatus.NotRunning, RoomService.DescribeTimer(tracked, now));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new TimerCommandOutcome(TimerCommandStatus.Applied, RoomService.DescribeTimer(tracked, clock.GetUtcNow()));
    }

    public async Task<TimerCommandOutcome> ResetAsync(
        Room room,
        Participant participant,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new TimerCommandOutcome(TimerCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanControlTimer(participant.Role))
        {
            return new TimerCommandOutcome(TimerCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        RoomTimer.Reset(tracked);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new TimerCommandOutcome(TimerCommandStatus.Applied, RoomService.DescribeTimer(tracked, clock.GetUtcNow()));
    }
}
