using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Users;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

internal enum FacilitatorChangeStatus
{
    Changed,

    /// <summary>The asked-for person already is the facilitator: nothing to do, nothing to announce.</summary>
    Unchanged,
    RoomClosed,

    /// <summary>Handing the role over is the facilitator's to do; anyone else may only take it.</summary>
    NotFacilitator,
    TargetNotFound,

    /// <summary>The chosen person is not online (or not a member any more), so the role would land on nobody.</summary>
    TargetUnavailable,
    TooSoon,
}

internal sealed record FacilitatorChangeOutcome(
    FacilitatorChangeStatus Status,
    FacilitatorChangedEvent? Change = null,
    TimeSpan? RetryAfter = null);

/// <summary>
/// Allows one facilitator change per person every few seconds. It stops a double click or two people fighting over
/// the role from flooding the room with changes. In memory, which suits the single-instance deployment.
/// </summary>
internal sealed class FacilitatorChangeLimiter(TimeProvider clock)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _last = new();

    /// <summary>Null when the person may change now (and records it); otherwise how long to wait.</summary>
    public TimeSpan? TryAcquire(Guid userId)
    {
        var now = clock.GetUtcNow();
        if (_last.Count > 1024)
        {
            foreach (var (key, at) in _last)
            {
                if (now - at >= Interval)
                {
                    _last.TryRemove(key, out _);
                }
            }
        }

        while (true)
        {
            if (!_last.TryGetValue(userId, out var previous))
            {
                if (_last.TryAdd(userId, now))
                {
                    return null;
                }

                continue;
            }

            var wait = previous + Interval - now;
            if (wait > TimeSpan.Zero)
            {
                return wait;
            }

            if (_last.TryUpdate(userId, now, previous))
            {
                return null;
            }
        }
    }

    /// <summary>Gives the slot back when a change that took it did not happen after all.</summary>
    public void Release(Guid userId) => _last.TryRemove(userId, out _);
}

/// <summary>
/// Moves the facilitator role. Whoever asks, there is exactly one facilitator before and after: the current one is
/// demoted to Voter and saved first, then the new one is promoted, both in one transaction that holds the room row
/// (the filtered unique index on the role is the backstop if anything ever slips past the lock).
/// </summary>
internal sealed partial class FacilitatorService(
    PlanningPokerDbContext db,
    TimeProvider clock,
    FacilitatorChangeLimiter limiter,
    ILogger<FacilitatorService> logger)
{
    public async Task<FacilitatorChangeOutcome> ChangeAsync(
        Room room,
        Participant caller,
        Guid? targetId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(caller);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        if (tracked.Status == RoomStatus.Closed)
        {
            return new FacilitatorChangeOutcome(FacilitatorChangeStatus.RoomClosed);
        }

        // Everything below reads state under the lock: the caller's role may have changed since the request began.
        var people = await db.Participants
            .Include(p => p.User)
            .Where(p => p.RoomId == room.Id)
            .ToListAsync(cancellationToken);
        var me = people.SingleOrDefault(p => p.Id == caller.Id);
        var current = people.SingleOrDefault(p => p.Role == ParticipantRole.Facilitator);
        if (me is null || current is null)
        {
            return new FacilitatorChangeOutcome(FacilitatorChangeStatus.TargetNotFound);
        }

        var takeOver = targetId is null || targetId == me.Id;
        var target = takeOver ? me : people.SingleOrDefault(p => p.Id == targetId);
        if (target is null)
        {
            return new FacilitatorChangeOutcome(FacilitatorChangeStatus.TargetNotFound);
        }

        if (!takeOver && me.Id != current.Id)
        {
            return new FacilitatorChangeOutcome(FacilitatorChangeStatus.NotFacilitator);
        }

        if (target.Id == current.Id)
        {
            return new FacilitatorChangeOutcome(FacilitatorChangeStatus.Unchanged);
        }

        if (!takeOver && (!target.IsConnected || target.User is not { MembershipState: MembershipState.Active }))
        {
            return new FacilitatorChangeOutcome(FacilitatorChangeStatus.TargetUnavailable);
        }

        if (me.UserId is { } userId && limiter.TryAcquire(userId) is { } wait)
        {
            return new FacilitatorChangeOutcome(FacilitatorChangeStatus.TooSoon, RetryAfter: wait);
        }

        var now = clock.GetUtcNow();
        try
        {
            current.Role = ParticipantRole.Voter;
            await db.SaveChangesAsync(cancellationToken);

            target.Role = ParticipantRole.Facilitator;
            tracked.FacilitatorParticipantId = target.Id;
            var change = new FacilitatorChange
            {
                Id = Guid.CreateVersion7(),
                RoomId = room.Id,
                Kind = takeOver ? FacilitatorChangeKind.TookOver : FacilitatorChangeKind.Assigned,
                FromParticipantId = current.Id,
                ToParticipantId = target.Id,
                ByParticipantId = me.Id,
                At = now,
            };
            db.FacilitatorChanges.Add(change);
            await db.SaveChangesAsync(cancellationToken);

            var revision = await db.FacilitatorChanges.CountAsync(c => c.RoomId == room.Id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            LogChanged(logger, room.Id, change.Kind, current.Id, target.Id);
            var names = people.ToDictionary(p => p.Id, p => p.DisplayName);
            return new FacilitatorChangeOutcome(
                FacilitatorChangeStatus.Changed,
                new FacilitatorChangedEvent(revision, RoomService.DescribeChange(change, names)));
        }
        catch
        {
            if (me.UserId is { } failedUser)
            {
                limiter.Release(failedUser);
            }

            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Facilitator of room {RoomId} changed ({Kind}) from participant {From} to participant {To}")]
    private static partial void LogChanged(ILogger logger, Guid roomId, FacilitatorChangeKind kind, Guid from, Guid to);
}
