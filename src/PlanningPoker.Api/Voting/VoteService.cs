using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Voting;

internal enum VoteStatus
{
    Recorded,
    RoomClosed,
    ObserverCannotVote,
    UnknownCard,
    NotVoting,
}

internal sealed record VoteOutcome(VoteStatus Status, Guid StoryId = default, int Round = 0, int? LatencySeconds = null);

internal enum RevealStatus
{
    Revealed,
    RoomClosed,
    NotFacilitator,
    AlreadyRevealed,
    NoVotes,
    NoStory,
}

internal sealed record RevealOutcome(RevealStatus Status, RevealedResult? Result = null, TimerInfo? Timer = null);

internal enum RevoteStatus
{
    Started,
    RoomClosed,
    NotFacilitator,
    NotRevealed,
    NoStory,
}

internal sealed record RevoteOutcome(RevoteStatus Status, RoundReset? Reset = null, TimerInfo? Timer = null);

internal enum ClearVotesStatus
{
    Cleared,
    RoomClosed,
    NotFacilitator,
    NoStory,
    AlreadyRevealed,
    NoVotes,
}

internal sealed record ClearVotesOutcome(ClearVotesStatus Status, RoundReset? Reset = null);

/// <summary>
/// Casting votes and revealing a round. Both take a row lock on the story being voted on, so a vote can never land
/// after a reveal has read the votes: whichever transaction gets the lock first wins and the other sees the result.
/// </summary>
internal sealed class VoteService(PlanningPokerDbContext db, RoomService rooms, TimeProvider clock)
{
    public async Task<VoteOutcome> CastVoteAsync(
        Room room,
        Participant participant,
        string? card,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new VoteOutcome(VoteStatus.RoomClosed);
        }

        if (!RoomPermissions.CanVote(participant.Role))
        {
            return new VoteOutcome(VoteStatus.ObserverCannotVote);
        }

        var chosen = Decks.Find(Decks.For(room), card);
        if (chosen is null)
        {
            return new VoteOutcome(VoteStatus.UnknownCard);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var story = await StoryRowLock.VotingAsync(db, room.Id, cancellationToken);
        if (story is null)
        {
            return new VoteOutcome(VoteStatus.NotVoting);
        }

        var now = clock.GetUtcNow();
        var vote = await db.Votes.SingleOrDefaultAsync(
            v => v.StoryId == story.Id && v.ParticipantId == participant.Id && v.Round == story.CurrentRound,
            cancellationToken);
        if (vote is null)
        {
            db.Votes.Add(new Vote
            {
                Id = Guid.CreateVersion7(),
                StoryId = story.Id,
                ParticipantId = participant.Id,
                Round = story.CurrentRound,
                CardLabel = chosen.Label,
                NumericValue = chosen.Value,
                SubmittedAt = now,
            });
        }
        else
        {
            vote.CardLabel = chosen.Label;
            vote.NumericValue = chosen.Value;
            vote.SubmittedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VoteOutcome(
            VoteStatus.Recorded, story.Id, story.CurrentRound, RoomService.VoteLatency(story.RoundStartedAt, now));
    }

    public async Task<RevealOutcome> RevealAsync(Room room, Participant participant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new RevealOutcome(RevealStatus.RoomClosed);
        }

        if (!RoomPermissions.CanReveal(participant.Role))
        {
            return new RevealOutcome(RevealStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var current = await StoryRowLock.CurrentAsync(db, room.Id, cancellationToken);
        if (current is null)
        {
            return new RevealOutcome(RevealStatus.NoStory);
        }

        if (current.Status == StoryStatus.Revealed)
        {
            return new RevealOutcome(RevealStatus.AlreadyRevealed);
        }

        if (current.Status != StoryStatus.Voting)
        {
            return new RevealOutcome(RevealStatus.NoStory);
        }

        var story = current;

        var votes = await db.Votes
            .Where(v => v.StoryId == story.Id && v.Round == story.CurrentRound)
            .Select(v => v.CardLabel)
            .ToListAsync(cancellationToken);
        if (votes.Count == 0)
        {
            return new RevealOutcome(RevealStatus.NoVotes);
        }

        // A unanimous numeric card is recorded as the story's estimate. Anything else leaves it for the facilitator.
        var stats = VoteStats.Compute(Decks.For(room), votes);
        var agreed = stats.ConsensusCard is { } label && Decks.Find(Decks.For(room), label)?.Value is not null
            ? label
            : null;

        story.Status = StoryStatus.Revealed;
        story.EstimatedAt = clock.GetUtcNow();
        story.FinalEstimate = agreed;
        var timer = RoomService.ClearTimerIfActive(TrackedRoom(room.Id), clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RevealOutcome(RevealStatus.Revealed, await rooms.BuildResultAsync(room, story, cancellationToken), timer);
    }

    public async Task<RevoteOutcome> RevoteAsync(Room room, Participant participant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new RevoteOutcome(RevoteStatus.RoomClosed);
        }

        if (!RoomPermissions.CanRevote(participant.Role))
        {
            return new RevoteOutcome(RevoteStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var story = await StoryRowLock.CurrentAsync(db, room.Id, cancellationToken);
        if (story is null)
        {
            return new RevoteOutcome(RevoteStatus.NoStory);
        }

        if (story.Status != StoryStatus.Revealed)
        {
            return new RevoteOutcome(RevoteStatus.NotRevealed);
        }

        // Previous votes stay on the old round; the new one starts empty on the same story.
        story.CurrentRound++;
        story.Status = StoryStatus.Voting;
        story.FinalEstimate = null;
        story.EstimatedAt = null;
        story.RoundStartedAt = clock.GetUtcNow();
        var timer = RoomService.ClearTimerIfActive(TrackedRoom(room.Id), clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RevoteOutcome(
            RevoteStatus.Started, new RoundReset(story.Id, story.CurrentRound, story.RoundStartedAt), timer);
    }

    /// <summary>
    /// Wipes the cards of the round still being voted on, in place: the round number stays, the round's clock
    /// restarts, and the countdown is left alone. A revealed round is not cleared (Re-vote starts a new one).
    /// </summary>
    public async Task<ClearVotesOutcome> ClearVotesAsync(
        Room room,
        Participant participant,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (room.Status == RoomStatus.Closed)
        {
            return new ClearVotesOutcome(ClearVotesStatus.RoomClosed);
        }

        if (!RoomPermissions.CanClearVotes(participant.Role))
        {
            return new ClearVotesOutcome(ClearVotesStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var story = await StoryRowLock.CurrentAsync(db, room.Id, cancellationToken);
        if (story is null || story.Status is StoryStatus.Pending or StoryStatus.Skipped)
        {
            return new ClearVotesOutcome(ClearVotesStatus.NoStory);
        }

        if (story.Status == StoryStatus.Revealed)
        {
            return new ClearVotesOutcome(ClearVotesStatus.AlreadyRevealed);
        }

        var cast = await db.Votes
            .Where(v => v.StoryId == story.Id && v.Round == story.CurrentRound)
            .ToListAsync(cancellationToken);
        if (cast.Count == 0)
        {
            return new ClearVotesOutcome(ClearVotesStatus.NoVotes);
        }

        db.Votes.RemoveRange(cast);
        story.RoundStartedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ClearVotesOutcome(
            ClearVotesStatus.Cleared, new RoundReset(story.Id, story.CurrentRound, story.RoundStartedAt));
    }

    private Room TrackedRoom(Guid roomId) => db.Rooms.Local.First(r => r.Id == roomId);
}
