using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Users;
using PlanningPoker.Domain.Voting;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

internal enum JoinStatus
{
    Joined,

    /// <summary>The person was already in the room: the same participant, nothing new happened.</summary>
    Resumed,
    RoomNotFound,
    RoomArchived,
    InvalidPassphrase,
    RoomClosed,
}

internal sealed record JoinOutcome(JoinStatus Status, Participant? Participant = null);

internal sealed record CreatedRoom(Room Room, Participant Facilitator);

internal enum ChangeDeckStatus
{
    Changed,
    RoomClosed,
    NotFacilitator,
    VotesInProgress,
}

internal sealed record ChangeDeckOutcome(ChangeDeckStatus Status, DeckChangedEvent? Change = null);

internal enum CloseRoomStatus
{
    Closed,
    NotFacilitator,
    AlreadyClosed,
}

internal sealed record CloseRoomOutcome(CloseRoomStatus Status, RoomClosedEvent? Change = null);

internal sealed class RoomService(PlanningPokerDbContext db, TimeProvider clock)
{
    public const string DefaultStoryTitle = "Story 1";

    public const int ActivityLength = 10;

    private const int MaxCodeAttempts = 5;

    public async Task<CreatedRoom> CreateRoomAsync(ValidCreateRoom input, User user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(user);

        var passphraseHash = input.Passphrase is null ? null : PassphraseHasher.Hash(input.Passphrase);
        var customDeckJson = input.CustomDeck is null ? null : JsonSerializer.Serialize(input.CustomDeck);

        for (var attempt = 1; ; attempt++)
        {
            var now = clock.GetUtcNow();
            var room = new Room
            {
                Id = Guid.CreateVersion7(),
                Code = JoinCode.Generate(),
                Name = input.Name,
                PassphraseHash = passphraseHash,
                DeckKind = input.DeckKind,
                CustomDeckJson = customDeckJson,
                TimerSecondsDefault = input.TimerSecondsDefault,
                Status = RoomStatus.Open,
                CreatedAt = now,
                CreatedByUserId = user.Id,
            };
            var facilitator = new Participant
            {
                Id = Guid.CreateVersion7(),
                Room = room,
                DisplayName = ParticipantNames.For(user),
                UserId = user.Id,
                Role = ParticipantRole.Facilitator,
                JoinedAt = now,
                LastSeenAt = now,
            };
            room.Participants.Add(facilitator);

            // Every room starts with one story open for voting; the facilitator can add more later.
            var firstStory = new Story
            {
                Id = Guid.CreateVersion7(),
                Title = DefaultStoryTitle,
                Status = StoryStatus.Voting,
                SortOrder = 1,
                CurrentRound = 1,
                CreatedAt = now,
                RoundStartedAt = now,
            };
            room.Stories.Add(firstStory);

            try
            {
                // The room and its facilitator reference each other, so the facilitator is linked in a second
                // save. Both saves commit together or not at all.
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                db.Rooms.Add(room);
                await db.SaveChangesAsync(cancellationToken);
                room.FacilitatorParticipantId = facilitator.Id;
                room.CurrentStoryId = firstStory.Id;
                db.FacilitatorChanges.Add(new FacilitatorChange
                {
                    Id = Guid.CreateVersion7(),
                    RoomId = room.Id,
                    Kind = FacilitatorChangeKind.Created,
                    ToParticipantId = facilitator.Id,
                    ByParticipantId = facilitator.Id,
                    At = now,
                });
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new CreatedRoom(room, facilitator);
            }
            catch (DbUpdateException ex) when (
                attempt < MaxCodeAttempts && UniqueViolations.IsViolationOf(ex, UniqueViolations.RoomCodeIndex))
            {
                // Astronomically unlikely code collision: draw a new code.
                db.ChangeTracker.Clear();
            }
        }
    }

    public Task<Room?> FindRoomAsync(string code, CancellationToken cancellationToken)
    {
        var normalized = JoinCode.Normalize(code);
        if (!JoinCode.IsWellFormed(normalized))
        {
            return Task.FromResult<Room?>(null);
        }

        return db.Rooms.AsNoTracking().SingleOrDefaultAsync(r => r.Code == normalized, cancellationToken);
    }

    public async Task<JoinOutcome> JoinAsync(string code, User user, ValidJoinRoom input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(input);

        var room = await FindRoomAsync(code, cancellationToken);
        if (room is null)
        {
            return new JoinOutcome(JoinStatus.RoomNotFound);
        }

        if (room.IsArchived)
        {
            return new JoinOutcome(JoinStatus.RoomArchived);
        }

        // Signing in again (or on another device) is the same participant, so no passphrase and no new row. This
        // is also how a closed room's history stays reachable to the people who were in it.
        var existing = await ResumeAsync(room, user, cancellationToken);
        if (existing is not null)
        {
            return new JoinOutcome(JoinStatus.Resumed, existing);
        }

        if (room.PassphraseHash is not null
            && (input.Passphrase is null || !PassphraseHasher.Verify(input.Passphrase, room.PassphraseHash)))
        {
            return new JoinOutcome(JoinStatus.InvalidPassphrase);
        }

        if (room.Status == RoomStatus.Closed)
        {
            return new JoinOutcome(JoinStatus.RoomClosed);
        }

        var now = clock.GetUtcNow();
        var participant = new Participant
        {
            Id = Guid.CreateVersion7(),
            RoomId = room.Id,
            DisplayName = ParticipantNames.For(user),
            UserId = user.Id,
            Role = input.Role,
            JoinedAt = now,
            LastSeenAt = now,
        };

        try
        {
            db.Participants.Add(participant);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (UniqueViolations.IsViolationOf(ex, UniqueViolations.ParticipantUserIndex))
        {
            // The same person joined twice at once (two tabs): the other request won, so this is a rejoin.
            db.ChangeTracker.Clear();
            var winner = await ResumeAsync(room, user, cancellationToken);
            return winner is null
                ? throw new InvalidOperationException("A duplicate participant row vanished.")
                : new JoinOutcome(JoinStatus.Resumed, winner);
        }

        return new JoinOutcome(JoinStatus.Joined, participant);
    }

    /// <summary>The user's participant in <paramref name="room"/>, with the name refreshed from their account, or null.</summary>
    private async Task<Participant?> ResumeAsync(Room room, User user, CancellationToken cancellationToken)
    {
        var participant = await db.Participants.SingleOrDefaultAsync(
            p => p.RoomId == room.Id && p.UserId == user.Id,
            cancellationToken);
        if (participant is null)
        {
            return null;
        }

        var name = ParticipantNames.For(user);
        if (participant.DisplayName != name)
        {
            participant.DisplayName = name;
            await db.SaveChangesAsync(cancellationToken);
        }

        db.Entry(participant).State = EntityState.Detached;
        return participant;
    }

    /// <summary>The participant in <paramref name="room"/> that the user with <paramref name="userId"/> is, or null.</summary>
    public Task<Participant?> FindParticipantAsync(Room room, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        return db.Participants
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.RoomId == room.Id && p.UserId == userId, cancellationToken);
    }

    /// <summary>The snapshot as seen by <paramref name="participantId"/>, or null if they no longer exist.</summary>
    public async Task<RoomSnapshot?> BuildSnapshotForAsync(Guid participantId, CancellationToken cancellationToken)
    {
        var you = await db.Participants
            .AsNoTracking()
            .Include(p => p.Room)
            .SingleOrDefaultAsync(p => p.Id == participantId, cancellationToken);
        return you is null ? null : await BuildSnapshotAsync(you.Room, you, cancellationToken);
    }

    /// <summary>The story the board is on, or null when the room has not selected one.</summary>
    public static Story? CurrentStory(Room room, IEnumerable<Story> stories)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(stories);
        return room.CurrentStoryId is Guid id ? stories.FirstOrDefault(s => s.Id == id) : null;
    }

    /// <summary>Every card of a round with the statistics. Only call this for a revealed story.</summary>
    public async Task<RevealedResult> BuildResultAsync(Room room, Story story, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(story);

        var cast = await db.Votes
            .AsNoTracking()
            .Where(v => v.StoryId == story.Id && v.Round == story.CurrentRound)
            .OrderBy(v => v.SubmittedAt)
            .Select(v => new RevealedVote(v.ParticipantId, v.Participant.DisplayName, v.CardLabel))
            .ToListAsync(cancellationToken);

        var stats = VoteStats.Compute(Decks.For(room), [.. cast.Select(v => v.Card)]);
        return new RevealedResult(story.Id, story.CurrentRound, cast, stats, story.FinalEstimate);
    }

    /// <summary>
    /// Whole seconds from the round opening to a card, or null when the start was not recorded. Never negative, so a
    /// clock step cannot show a negative time.
    /// </summary>
    public static int? VoteLatency(DateTimeOffset? roundStartedAt, DateTimeOffset submittedAt)
    {
        return roundStartedAt is { } started
            ? (int)Math.Max(0, Math.Floor((submittedAt - started).TotalSeconds))
            : null;
    }

    /// <summary>The Active tab: stories still to do (pending or voting) and the one on the board, in display order.</summary>
    private async Task<List<Story>> ActiveStoryRowsAsync(Room room, CancellationToken cancellationToken)
    {
        var current = room.CurrentStoryId ?? Guid.Empty;
        return await db.Stories
            .AsNoTracking()
            .Where(s => s.RoomId == room.Id
                && (s.Id == current || s.Status == StoryStatus.Pending || s.Status == StoryStatus.Voting))
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);
    }

    /// <summary>How many stories each tab holds.</summary>
    public async Task<StoryCounts> CountStoriesAsync(Room room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        var current = room.CurrentStoryId ?? Guid.Empty;
        var all = await db.Stories.AsNoTracking().CountAsync(s => s.RoomId == room.Id, cancellationToken);
        var active = await db.Stories.AsNoTracking().CountAsync(
            s => s.RoomId == room.Id
                && (s.Id == current || s.Status == StoryStatus.Pending || s.Status == StoryStatus.Voting),
            cancellationToken);
        return new StoryCounts(active, all - active, all);
    }

    /// <summary>One page of a tab's stories, in display order.</summary>
    public async Task<StoryPage> GetStoryPageAsync(
        Room room, StoryTab tab, int offset, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        var current = room.CurrentStoryId ?? Guid.Empty;
        var query = db.Stories.AsNoTracking().Where(s => s.RoomId == room.Id);
        query = tab switch
        {
            StoryTab.Active => query.Where(s => s.Id == current || s.Status == StoryStatus.Pending || s.Status == StoryStatus.Voting),
            StoryTab.Completed => query.Where(s => s.Id != current && (s.Status == StoryStatus.Revealed || s.Status == StoryStatus.Skipped)),
            _ => query,
        };
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return new StoryPage(
            await DescribeStoriesAsync(rows, cancellationToken),
            total,
            offset,
            limit,
            await CountStoriesAsync(room, cancellationToken));
    }

    /// <summary>Story rows as the API shows them, with how many cards each has had (counts only, never cards).</summary>
    private async Task<List<StoryInfo>> DescribeStoriesAsync(IReadOnlyList<Story> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(s => s.Id).ToList();
        var counts = ids.Count == 0
            ? []
            : await db.Votes
                .AsNoTracking()
                .Where(v => ids.Contains(v.StoryId))
                .GroupBy(v => v.StoryId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return
        [
            .. rows.Select(s => new StoryInfo(
                s.Id,
                s.Title,
                s.Description,
                s.Status,
                s.SortOrder,
                s.CurrentRound,
                s.FinalEstimate,
                counts.GetValueOrDefault(s.Id),
                s.Status == StoryStatus.Voting ? s.RoundStartedAt : null,
                s.Source,
                s.Source == StorySource.GitHubIssue ? s.ExternalKey : null,
                s.Source == StorySource.GitHubIssue ? s.ExternalUrl : null,
                s.IssueState,
                s.IssueKind,
                s.HasBody,
                s.BodyVersion,
                s.BodyTruncated,
                s.FetchStatus,
                s.FetchedAt)),
        ];
    }

    public async Task<RoomSnapshot> BuildSnapshotAsync(Room room, Participant you, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(you);

        var storyRows = await ActiveStoryRowsAsync(room, cancellationToken);
        var stories = await DescribeStoriesAsync(storyRows, cancellationToken);
        var storyCounts = await CountStoriesAsync(room, cancellationToken);
        var current = CurrentStory(room, storyRows);

        // Who has voted, and the caller's own card. Other people's cards are never read into the snapshot here.
        var voters = new Dictionary<Guid, int?>();
        string? myVote = null;
        if (current is not null)
        {
            var votes = await db.Votes
                .AsNoTracking()
                .Where(v => v.StoryId == current.Id && v.Round == current.CurrentRound)
                .Select(v => new { v.ParticipantId, v.CardLabel, v.SubmittedAt })
                .ToListAsync(cancellationToken);
            voters = votes.ToDictionary(v => v.ParticipantId, v => VoteLatency(current.RoundStartedAt, v.SubmittedAt));
            myVote = votes.FirstOrDefault(v => v.ParticipantId == you.Id)?.CardLabel;
        }

        var participantRows = await db.Participants
            .AsNoTracking()
            .Include(p => p.User)
            .Where(p => p.RoomId == room.Id)
            .OrderBy(p => p.JoinedAt)
            .ThenBy(p => p.DisplayName)
            .ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
        var participants = participantRows
            .Select(p => Describe(p, voters.ContainsKey(p.Id), voters.GetValueOrDefault(p.Id)))
            .ToList();
        var yourRow = participantRows.FirstOrDefault(p => p.Id == you.Id);
        var (activity, revision) = await FacilitatorActivityAsync(room, participantRows, cancellationToken);

        var result = current is { Status: StoryStatus.Revealed }
            ? await BuildResultAsync(room, current, cancellationToken)
            : null;

        var customDeck = room.CustomDeckJson is null
            ? null
            : JsonSerializer.Deserialize<List<string>>(room.CustomDeckJson);

        return new RoomSnapshot(
            new RoomInfo(
                room.Code,
                room.Name,
                room.DeckKind,
                customDeck,
                room.TimerSecondsDefault,
                room.Status,
                room.PassphraseHash is not null,
                room.CreatedAt,
                room.ClosedAt,
                [.. Decks.For(room).Select(c => c.Label)],
                room.DefaultGitHubRepository),
            new YouInfo(you.Id, you.DisplayName, you.Role, myVote, yourRow?.User?.Login, yourRow?.User?.AvatarUrl),
            participants,
            stories,
            storyCounts,
            current?.Id,
            result,
            DescribeTimer(room, clock.GetUtcNow()),
            activity,
            revision);
    }

    /// <summary>A participant as the room sees them. <paramref name="participant"/> must have its user loaded.</summary>
    public static ParticipantInfo Describe(Participant participant, bool hasVoted, int? voteLatencySeconds)
    {
        ArgumentNullException.ThrowIfNull(participant);
        return new ParticipantInfo(
            participant.Id,
            participant.DisplayName,
            participant.Role,
            participant.IsConnected,
            participant.JoinedAt,
            hasVoted,
            voteLatencySeconds,
            participant.User?.Login,
            participant.User?.AvatarUrl);
    }

    /// <summary>How many changes the facilitator role has had, and the latest few (newest first) with names.</summary>
    public async Task<(IReadOnlyList<FacilitatorActivityInfo> Latest, int Revision)> FacilitatorActivityAsync(
        Room room,
        IReadOnlyCollection<Participant> participants,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participants);

        var revision = await db.FacilitatorChanges.AsNoTracking().CountAsync(c => c.RoomId == room.Id, cancellationToken);
        var rows = await db.FacilitatorChanges
            .AsNoTracking()
            .Where(c => c.RoomId == room.Id)
            .OrderByDescending(c => c.At)
            .ThenByDescending(c => c.Id)
            .Take(ActivityLength)
            .ToListAsync(cancellationToken);
        var names = participants.ToDictionary(p => p.Id, p => p.DisplayName);
        return ([.. rows.Select(c => DescribeChange(c, names))], revision);
    }

    public static FacilitatorActivityInfo DescribeChange(FacilitatorChange change, IReadOnlyDictionary<Guid, string> names)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(names);
        string Name(Guid id) => names.GetValueOrDefault(id, "Someone");
        return new FacilitatorActivityInfo(
            change.Kind,
            change.At,
            change.FromParticipantId,
            change.FromParticipantId is { } from ? Name(from) : null,
            change.ToParticipantId,
            Name(change.ToParticipantId),
            change.ByParticipantId,
            Name(change.ByParticipantId));
    }

    /// <summary>Builds the countdown view from a room row, expiring it in-memory if it is already due.</summary>
    public static TimerInfo DescribeTimer(Room room, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        RoomTimer.ExpireIfDue(room, now);
        return new TimerInfo(
            room.TimerStatus,
            room.TimerDurationSeconds,
            RoomTimer.RemainingSeconds(room, now),
            room.TimerStatus == TimerStatus.Running ? room.TimerEndsAt : null,
            now);
    }

    /// <summary>Clears an active countdown on a row already locked in the current transaction.</summary>
    public static TimerInfo? ClearTimerIfActive(Room room, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        RoomTimer.ExpireIfDue(room, now);
        if (room.TimerStatus == TimerStatus.Idle)
        {
            return null;
        }

        RoomTimer.Clear(room);
        return DescribeTimer(room, now);
    }

    public async Task<ChangeDeckOutcome> ChangeDeckAsync(
        Room room,
        Participant participant,
        ValidDeck deck,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(deck);

        if (room.Status == RoomStatus.Closed)
        {
            return new ChangeDeckOutcome(ChangeDeckStatus.RoomClosed);
        }

        if (!RoomPermissions.CanChangeDeck(participant.Role))
        {
            return new ChangeDeckOutcome(ChangeDeckStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var current = await StoryRowLock.CurrentAsync(db, room.Id, cancellationToken);
        if (current is { Status: StoryStatus.Voting }
            && await db.Votes.AnyAsync(
                v => v.StoryId == current.Id && v.Round == current.CurrentRound, cancellationToken))
        {
            return new ChangeDeckOutcome(ChangeDeckStatus.VotesInProgress);
        }

        // The revealed result is recomputed from the current deck, so a change would make those cards invalid.
        if (current is { Status: StoryStatus.Revealed })
        {
            return new ChangeDeckOutcome(ChangeDeckStatus.VotesInProgress);
        }

        var tracked = await db.Rooms.SingleAsync(r => r.Id == room.Id, cancellationToken);
        tracked.DeckKind = deck.DeckKind;
        tracked.CustomDeckJson = deck.CustomDeck is null ? null : JsonSerializer.Serialize(deck.CustomDeck);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new ChangeDeckOutcome(
            ChangeDeckStatus.Changed,
            new DeckChangedEvent(
                tracked.DeckKind,
                deck.CustomDeck,
                [.. Decks.For(tracked).Select(c => c.Label)]));
    }

    /// <summary>The Active stories, the tab counts, the current id, and a result if the current story is revealed.</summary>
    public async Task<StoriesChangedEvent> BuildStoriesChangedAsync(Room room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);

        var storyRows = await ActiveStoryRowsAsync(room, cancellationToken);
        var stories = await DescribeStoriesAsync(storyRows, cancellationToken);
        var storyCounts = await CountStoriesAsync(room, cancellationToken);
        var current = CurrentStory(room, storyRows);
        var result = current is { Status: StoryStatus.Revealed }
            ? await BuildResultAsync(room, current, cancellationToken)
            : null;
        return new StoriesChangedEvent(stories, storyCounts, current?.Id, result);
    }

    public async Task<CloseRoomOutcome> CloseAsync(
        Room room,
        Participant participant,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(participant);

        if (!RoomPermissions.CanClose(participant.Role))
        {
            return new CloseRoomOutcome(CloseRoomStatus.NotFacilitator);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var tracked = await StoryRowLock.RoomAsync(db, room.Id, cancellationToken);
        if (tracked.Status == RoomStatus.Closed)
        {
            return new CloseRoomOutcome(CloseRoomStatus.AlreadyClosed);
        }

        var now = clock.GetUtcNow();
        tracked.Status = RoomStatus.Closed;
        tracked.ClosedAt = now;
        RoomTimer.Clear(tracked);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CloseRoomOutcome(CloseRoomStatus.Closed, new RoomClosedEvent(now));
    }
}
