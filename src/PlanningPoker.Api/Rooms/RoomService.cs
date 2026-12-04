using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

internal enum JoinStatus
{
    Joined,
    RoomNotFound,
    InvalidPassphrase,
    RoomClosed,
    DuplicateName,
}

internal sealed record JoinOutcome(JoinStatus Status, Participant? Participant = null, string? Token = null);

internal sealed record CreatedRoom(Room Room, Participant Facilitator, string Token);

internal sealed class RoomService(PlanningPokerDbContext db, TimeProvider clock)
{
    private const int MaxCodeAttempts = 5;

    public async Task<CreatedRoom> CreateRoomAsync(ValidCreateRoom input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var passphraseHash = input.Passphrase is null ? null : PassphraseHasher.Hash(input.Passphrase);
        var customDeckJson = input.CustomDeck is null ? null : JsonSerializer.Serialize(input.CustomDeck);

        for (var attempt = 1; ; attempt++)
        {
            var now = clock.GetUtcNow();
            var (token, tokenHash) = ParticipantToken.Create();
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
            };
            var facilitator = new Participant
            {
                Id = Guid.CreateVersion7(),
                Room = room,
                DisplayName = input.DisplayName,
                Role = ParticipantRole.Facilitator,
                TokenHash = tokenHash,
                JoinedAt = now,
                LastSeenAt = now,
            };
            room.Participants.Add(facilitator);

            try
            {
                // The room and its facilitator reference each other, so the facilitator is linked in a second
                // save. Both saves commit together or not at all.
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                db.Rooms.Add(room);
                await db.SaveChangesAsync(cancellationToken);
                room.FacilitatorParticipantId = facilitator.Id;
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new CreatedRoom(room, facilitator, token);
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

    public async Task<JoinOutcome> JoinAsync(string code, ValidJoinRoom input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var room = await FindRoomAsync(code, cancellationToken);
        if (room is null)
        {
            return new JoinOutcome(JoinStatus.RoomNotFound);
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

        // Names are compared with the database collation (case-insensitive by default). The unique index is
        // the real guard against two simultaneous joins; this check gives the common case a cheap answer.
        if (await db.Participants.AnyAsync(
                p => p.RoomId == room.Id && p.DisplayName == input.DisplayName,
                cancellationToken))
        {
            return new JoinOutcome(JoinStatus.DuplicateName);
        }

        var now = clock.GetUtcNow();
        var (token, tokenHash) = ParticipantToken.Create();
        var participant = new Participant
        {
            Id = Guid.CreateVersion7(),
            RoomId = room.Id,
            DisplayName = input.DisplayName,
            Role = input.Role,
            TokenHash = tokenHash,
            JoinedAt = now,
            LastSeenAt = now,
        };

        try
        {
            db.Participants.Add(participant);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (UniqueViolations.IsViolationOf(ex, UniqueViolations.ParticipantNameIndex))
        {
            return new JoinOutcome(JoinStatus.DuplicateName);
        }

        return new JoinOutcome(JoinStatus.Joined, participant, token);
    }

    /// <summary>The participant in <paramref name="room"/> who owns <paramref name="token"/>, or null.</summary>
    public async Task<Participant?> AuthenticateAsync(Room room, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var hash = ParticipantAuth.HashFor(token);
        return await db.Participants
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.RoomId == room.Id && p.TokenHash == hash, cancellationToken);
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

    public async Task<RoomSnapshot> BuildSnapshotAsync(Room room, Participant you, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(you);

        var participants = await db.Participants
            .AsNoTracking()
            .Where(p => p.RoomId == room.Id)
            .OrderBy(p => p.JoinedAt)
            .ThenBy(p => p.DisplayName)
            .Select(p => new ParticipantInfo(p.Id, p.DisplayName, p.Role, p.IsConnected, p.JoinedAt))
            .ToListAsync(cancellationToken);

        var stories = await db.Stories
            .AsNoTracking()
            .Where(s => s.RoomId == room.Id)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.CreatedAt)
            .Select(s => new StoryInfo(s.Id, s.Title, s.Status, s.SortOrder, s.CurrentRound))
            .ToListAsync(cancellationToken);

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
                room.ClosedAt),
            new YouInfo(you.Id, you.DisplayName, you.Role),
            participants,
            stories);
    }
}
