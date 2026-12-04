using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

internal enum StoryCommandStatus
{
    Changed,
    RoomClosed,
    NotFacilitator,
    NotFound,
    VotesInProgress,
    AlreadyComplete,
    InvalidOrder,
}

internal sealed record StoryCommandOutcome(StoryCommandStatus Status, StoriesChangedEvent? Change = null, TimerInfo? Timer = null);

/// <summary>Adds, edits, reorders, skips, and selects stories in a room. Facilitator only.</summary>
internal sealed class StoryService(PlanningPokerDbContext db, RoomService rooms, TimeProvider clock)
{
    public async Task<StoryCommandOutcome> AddAsync(
        Room room,
        Participant participant,
        ValidStoryDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(draft);

        if (room.Status == RoomStatus.Closed)
        {
            return new StoryCommandOutcome(StoryCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role))
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var nextOrder = await db.Stories
            .Where(s => s.RoomId == room.Id)
            .Select(s => (int?)s.SortOrder)
            .MaxAsync(cancellationToken);
        db.Stories.Add(new Story
        {
            Id = Guid.CreateVersion7(),
            RoomId = room.Id,
            Title = draft.Title,
            Description = draft.Description,
            Status = StoryStatus.Pending,
            SortOrder = (nextOrder ?? 0) + 1,
            CurrentRound = 1,
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new StoryCommandOutcome(
            StoryCommandStatus.Changed,
            await rooms.BuildStoriesChangedAsync(tracked, cancellationToken));
    }

    public async Task<StoryCommandOutcome> EditAsync(
        Room room,
        Participant participant,
        Guid storyId,
        ValidStoryDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(draft);

        if (room.Status == RoomStatus.Closed)
        {
            return new StoryCommandOutcome(StoryCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role))
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var story = await StoryRowLock.ByIdAsync(db, room.Id, storyId, cancellationToken);
        if (story is null)
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFound);
        }

        story.Title = draft.Title;
        story.Description = draft.Description;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new StoryCommandOutcome(
            StoryCommandStatus.Changed,
            await rooms.BuildStoriesChangedAsync(tracked, cancellationToken));
    }

    public async Task<StoryCommandOutcome> ReorderAsync(
        Room room,
        Participant participant,
        IReadOnlyList<Guid> order,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(order);

        if (room.Status == RoomStatus.Closed)
        {
            return new StoryCommandOutcome(StoryCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role))
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var stories = await db.Stories
            .Where(s => s.RoomId == room.Id)
            .ToListAsync(cancellationToken);
        var existing = stories.Select(s => s.Id).ToHashSet();
        if (order.Count != existing.Count
            || order.Distinct().Count() != order.Count
            || order.Any(id => !existing.Contains(id)))
        {
            return new StoryCommandOutcome(StoryCommandStatus.InvalidOrder);
        }

        for (var i = 0; i < order.Count; i++)
        {
            stories.Single(s => s.Id == order[i]).SortOrder = i + 1;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new StoryCommandOutcome(
            StoryCommandStatus.Changed,
            await rooms.BuildStoriesChangedAsync(tracked, cancellationToken));
    }

    public async Task<StoryCommandOutcome> SelectAsync(
        Room room,
        Participant participant,
        Guid storyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new StoryCommandOutcome(StoryCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role))
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var target = await StoryRowLock.ByIdAsync(db, room.Id, storyId, cancellationToken);
        if (target is null)
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFound);
        }

        if (tracked.CurrentStoryId == storyId)
        {
            await transaction.CommitAsync(cancellationToken);
            return new StoryCommandOutcome(
                StoryCommandStatus.Changed,
                await rooms.BuildStoriesChangedAsync(tracked, cancellationToken));
        }

        Story? current = null;
        if (tracked.CurrentStoryId is Guid currentId)
        {
            current = await StoryRowLock.ByIdAsync(db, room.Id, currentId, cancellationToken);
        }

        if (current is { Status: StoryStatus.Voting }
            && await db.Votes.AnyAsync(
                v => v.StoryId == current.Id && v.Round == current.CurrentRound, cancellationToken))
        {
            return new StoryCommandOutcome(StoryCommandStatus.VotesInProgress);
        }

        if (current is { Status: StoryStatus.Voting })
        {
            current.Status = StoryStatus.Pending;
        }

        if (target.Status is StoryStatus.Pending or StoryStatus.Skipped)
        {
            target.Status = StoryStatus.Voting;
        }

        tracked.CurrentStoryId = target.Id;
        var timer = RoomService.ClearTimerIfActive(tracked, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new StoryCommandOutcome(
            StoryCommandStatus.Changed,
            await rooms.BuildStoriesChangedAsync(tracked, cancellationToken),
            timer);
    }

    public async Task<StoryCommandOutcome> SkipAsync(
        Room room,
        Participant participant,
        Guid storyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new StoryCommandOutcome(StoryCommandStatus.RoomClosed);
        }

        if (!RoomPermissions.CanManageStories(participant.Role))
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        var target = await StoryRowLock.ByIdAsync(db, room.Id, storyId, cancellationToken);
        if (target is null)
        {
            return new StoryCommandOutcome(StoryCommandStatus.NotFound);
        }

        if (target.Status == StoryStatus.Revealed)
        {
            return new StoryCommandOutcome(StoryCommandStatus.AlreadyComplete);
        }

        if (target.Status != StoryStatus.Skipped)
        {
            target.Status = StoryStatus.Skipped;
        }

        var wasCurrent = tracked.CurrentStoryId == storyId;
        if (wasCurrent)
        {
            var next = await db.Stories
                .Where(s => s.RoomId == room.Id && s.Id != storyId && s.Status == StoryStatus.Pending)
                .OrderBy(s => s.SortOrder)
                .ThenBy(s => s.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (next is not null)
            {
                var locked = await StoryRowLock.ByIdAsync(db, room.Id, next.Id, cancellationToken);
                if (locked is not null)
                {
                    locked.Status = StoryStatus.Voting;
                    tracked.CurrentStoryId = locked.Id;
                }
            }
            else
            {
                tracked.CurrentStoryId = null;
            }
        }

        var timer = wasCurrent ? RoomService.ClearTimerIfActive(tracked, clock.GetUtcNow()) : null;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new StoryCommandOutcome(
            StoryCommandStatus.Changed,
            await rooms.BuildStoriesChangedAsync(tracked, cancellationToken),
            timer);
    }
}
