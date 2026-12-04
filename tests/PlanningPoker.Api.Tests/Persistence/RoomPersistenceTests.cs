using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Users;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Tests.Persistence;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class RoomPersistenceTests(SqlServerFixture sql)
{
    private static readonly DateTimeOffset _now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Migrations_apply_to_an_empty_database_and_match_the_model()
    {
        var connectionString = await sql.CreateEmptyDatabaseAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);

        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);

        Assert.Empty(await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(
            context.Database.GetMigrations(),
            await context.Database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken));
        Assert.False(context.Database.HasPendingModelChanges(), "Model changed without a new migration.");
    }

    [Fact]
    public async Task Room_participant_story_and_vote_round_trip()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;

        var room = NewRoom("ABC123");
        room.PassphraseHash = "hash";
        room.DeckKind = DeckKind.Custom;
        room.CustomDeckJson = """{"cards":["1","2","?"]}""";
        room.TimerSecondsDefault = 90;
        room.TimerStatus = TimerStatus.Paused;
        room.TimerDurationSeconds = 90;
        room.TimerRemainingSeconds = 12;
        var participant = NewParticipant(room, "Ada", ParticipantRole.Facilitator);
        participant.IsConnected = true;
        participant.LeftAt = _now.AddHours(1);
        var story = NewStory(room, "Login page");
        story.Description = "Build it";
        story.ExternalKey = "PP-1";
        story.ExternalUrl = "https://example.invalid/PP-1";
        story.SortOrder = 3;
        story.Status = StoryStatus.Revealed;
        story.FinalEstimate = "5";
        story.CurrentRound = 2;
        story.EstimatedAt = _now.AddMinutes(10);
        var vote = NewVote(story, participant, round: 2, label: "5", numeric: 5m);

        await using (var write = SqlServerFixture.CreateContext(connectionString))
        {
            write.Rooms.Add(room);
            await write.SaveChangesAsync(token);

            // Room and facilitator reference each other, so the facilitator is set in a second save
            // (the room has no facilitator until the first join completes).
            room.FacilitatorParticipantId = participant.Id;
            await write.SaveChangesAsync(token);
        }

        await using var read = SqlServerFixture.CreateContext(connectionString);
        var loaded = await read.Rooms
            .Include(r => r.Participants)
            .Include(r => r.Stories).ThenInclude(s => s.Votes)
            .SingleAsync(token);

        Assert.Equal(room.Id, loaded.Id);
        Assert.Equal("ABC123", loaded.Code);
        Assert.Equal("Sprint planning", loaded.Name);
        Assert.Equal("hash", loaded.PassphraseHash);
        Assert.Equal(DeckKind.Custom, loaded.DeckKind);
        Assert.Equal("""{"cards":["1","2","?"]}""", loaded.CustomDeckJson);
        Assert.Equal(90, loaded.TimerSecondsDefault);
        Assert.Equal(TimerStatus.Paused, loaded.TimerStatus);
        Assert.Equal(90, loaded.TimerDurationSeconds);
        Assert.Equal(12, loaded.TimerRemainingSeconds);
        Assert.Null(loaded.TimerEndsAt);
        Assert.Equal(RoomStatus.Open, loaded.Status);
        Assert.Equal(_now, loaded.CreatedAt);
        Assert.Null(loaded.ClosedAt);
        Assert.Equal(participant.Id, loaded.FacilitatorParticipantId);

        var loadedParticipant = Assert.Single(loaded.Participants);
        Assert.Equal("Ada", loadedParticipant.DisplayName);
        Assert.Equal(ParticipantRole.Facilitator, loadedParticipant.Role);
        Assert.True(loadedParticipant.IsConnected);
        Assert.Equal(_now, loadedParticipant.JoinedAt);
        Assert.Equal(_now, loadedParticipant.LastSeenAt);
        Assert.Equal(_now.AddHours(1), loadedParticipant.LeftAt);

        var loadedStory = Assert.Single(loaded.Stories);
        Assert.Equal("Login page", loadedStory.Title);
        Assert.Equal("Build it", loadedStory.Description);
        Assert.Equal("PP-1", loadedStory.ExternalKey);
        Assert.Equal("https://example.invalid/PP-1", loadedStory.ExternalUrl);
        Assert.Equal(3, loadedStory.SortOrder);
        Assert.Equal(StoryStatus.Revealed, loadedStory.Status);
        Assert.Equal("5", loadedStory.FinalEstimate);
        Assert.Equal(2, loadedStory.CurrentRound);
        Assert.Equal(_now.AddMinutes(10), loadedStory.EstimatedAt);

        var loadedVote = Assert.Single(loadedStory.Votes);
        Assert.Equal(vote.Id, loadedVote.Id);
        Assert.Equal(participant.Id, loadedVote.ParticipantId);
        Assert.Equal(2, loadedVote.Round);
        Assert.Equal("5", loadedVote.CardLabel);
        Assert.Equal(5m, loadedVote.NumericValue);
        Assert.Equal(_now, loadedVote.SubmittedAt);
    }

    [Fact]
    public async Task Enums_are_stored_as_readable_strings()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        var room = NewRoom("ENUM01");
        room.DeckKind = DeckKind.TShirt;
        NewParticipant(room, "Grace", ParticipantRole.Observer);
        NewStory(room, "Story").Status = StoryStatus.Skipped;

        await using var context = SqlServerFixture.CreateContext(connectionString);
        context.Rooms.Add(room);
        await context.SaveChangesAsync(token);

        var raw = await context.Database
            .SqlQuery<string>($"""
                SELECT r.DeckKind + '/' + r.Status + '/' + p.Role + '/' + s.Status AS [Value]
                FROM Rooms r
                JOIN Participants p ON p.RoomId = r.Id
                JOIN Stories s ON s.RoomId = r.Id
                """)
            .SingleAsync(token);

        Assert.Equal("TShirt/Open/Observer/Skipped", raw);
    }

    [Fact]
    public async Task Room_without_a_facilitator_is_allowed_and_null_optional_columns_round_trip()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        var room = NewRoom("NOFAC1");

        await using (var write = SqlServerFixture.CreateContext(connectionString))
        {
            write.Rooms.Add(room);
            await write.SaveChangesAsync(token);
        }

        await using var read = SqlServerFixture.CreateContext(connectionString);
        var loaded = await read.Rooms.SingleAsync(token);
        Assert.Null(loaded.FacilitatorParticipantId);
        Assert.Null(loaded.PassphraseHash);
        Assert.Null(loaded.CustomDeckJson);
        Assert.Null(loaded.ClosedAt);
    }

    [Fact]
    public async Task Room_code_must_be_unique()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;

        await using var context = SqlServerFixture.CreateContext(connectionString);
        context.Rooms.Add(NewRoom("DUPE01"));
        await context.SaveChangesAsync(token);

        context.Rooms.Add(NewRoom("DUPE01"));
        await AssertViolatesAsync("IX_Rooms_Code", () => context.SaveChangesAsync(token));
    }

    [Fact]
    public async Task One_vote_per_participant_per_story_per_round()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        var room = NewRoom("VOTE01");
        var participant = NewParticipant(room, "Ada", ParticipantRole.Voter);
        var story = NewStory(room, "Story");
        NewVote(story, participant, round: 1, label: "3", numeric: 3m);

        await using var context = SqlServerFixture.CreateContext(connectionString);
        context.Rooms.Add(room);
        await context.SaveChangesAsync(token);

        // Same story, participant, and round: rejected.
        context.Votes.Add(new Vote
        {
            Id = Guid.NewGuid(),
            StoryId = story.Id,
            ParticipantId = participant.Id,
            Round = 1,
            CardLabel = "5",
            NumericValue = 5m,
            SubmittedAt = _now,
        });
        await AssertViolatesAsync("IX_Votes_StoryId_ParticipantId_Round", () => context.SaveChangesAsync(token));
        context.ChangeTracker.Clear();

        // A re-vote (next round) is allowed.
        context.Votes.Add(new Vote
        {
            Id = Guid.NewGuid(),
            StoryId = story.Id,
            ParticipantId = participant.Id,
            Round = 2,
            CardLabel = "5",
            NumericValue = 5m,
            SubmittedAt = _now,
        });
        await context.SaveChangesAsync(token);

        Assert.Equal(2, await context.Votes.CountAsync(token));
    }

    [Fact]
    public async Task Non_numeric_cards_store_a_null_numeric_value()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        var room = NewRoom("CARD01");
        var participant = NewParticipant(room, "Ada", ParticipantRole.Voter);
        var story = NewStory(room, "Story");
        NewVote(story, participant, round: 1, label: "?", numeric: null);

        await using (var write = SqlServerFixture.CreateContext(connectionString))
        {
            write.Rooms.Add(room);
            await write.SaveChangesAsync(token);
        }

        await using var read = SqlServerFixture.CreateContext(connectionString);
        var vote = await read.Votes.SingleAsync(token);
        Assert.Equal("?", vote.CardLabel);
        Assert.Null(vote.NumericValue);
    }

    [Fact]
    public async Task Custom_deck_json_must_be_valid_json()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        var room = NewRoom("JSON01");
        room.DeckKind = DeckKind.Custom;
        room.CustomDeckJson = "{not json";

        await using var context = SqlServerFixture.CreateContext(connectionString);
        context.Rooms.Add(room);

        await AssertViolatesAsync("CK_Rooms_CustomDeckJson_IsJson", () => context.SaveChangesAsync(token));
    }

    [Fact]
    public async Task Rounds_and_timers_must_be_in_range()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;

        await using var context = SqlServerFixture.CreateContext(connectionString);

        var negativeTimer = NewRoom("RNG001");
        negativeTimer.TimerSecondsDefault = -1;
        context.Rooms.Add(negativeTimer);
        await AssertViolatesAsync("CK_Rooms_TimerSecondsDefault", () => context.SaveChangesAsync(token));
        context.ChangeTracker.Clear();

        var negativeDuration = NewRoom("RNG003");
        negativeDuration.TimerDurationSeconds = -1;
        context.Rooms.Add(negativeDuration);
        await AssertViolatesAsync("CK_Rooms_TimerDurationSeconds", () => context.SaveChangesAsync(token));
        context.ChangeTracker.Clear();

        var negativeRemaining = NewRoom("RNG004");
        negativeRemaining.TimerRemainingSeconds = -1;
        context.Rooms.Add(negativeRemaining);
        await AssertViolatesAsync("CK_Rooms_TimerRemainingSeconds", () => context.SaveChangesAsync(token));
        context.ChangeTracker.Clear();

        var badStatus = NewRoom("RNG005");
        badStatus.TimerStatus = (TimerStatus)99;
        context.Rooms.Add(badStatus);
        await AssertViolatesAsync("CK_Rooms_TimerStatus", () => context.SaveChangesAsync(token));
        context.ChangeTracker.Clear();

        var roundZero = NewRoom("RNG002");
        NewStory(roundZero, "Story").CurrentRound = 0;
        context.Rooms.Add(roundZero);
        await AssertViolatesAsync("CK_Stories_CurrentRound", () => context.SaveChangesAsync(token));
    }

    [Fact]
    public async Task Deleting_a_room_by_hand_removes_everything_under_it()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        var keep = NewRoom("KEEP01");
        var keepParticipant = NewParticipant(keep, "Keep", ParticipantRole.Facilitator);
        NewVote(NewStory(keep, "Kept story"), keepParticipant, 1, "1", 1m);

        var remove = NewRoom("GONE01");
        var removeParticipant = NewParticipant(remove, "Gone", ParticipantRole.Facilitator);
        NewVote(NewStory(remove, "Removed story"), removeParticipant, 1, "2", 2m);

        await using var context = SqlServerFixture.CreateContext(connectionString);
        context.Rooms.AddRange(keep, remove);
        await context.SaveChangesAsync(token);
        keep.FacilitatorParticipantId = keepParticipant.Id;
        remove.FacilitatorParticipantId = removeParticipant.Id;
        await context.SaveChangesAsync(token);
        context.ChangeTracker.Clear();

        // Nothing deletes rooms automatically; only an explicit delete does, and it cascades.
        Assert.Equal(2, await context.Rooms.CountAsync(token));
        await context.Rooms.Where(r => r.Code == "GONE01").ExecuteDeleteAsync(token);

        Assert.Equal("KEEP01", (await context.Rooms.SingleAsync(token)).Code);
        Assert.Equal("Keep", (await context.Participants.SingleAsync(token)).DisplayName);
        Assert.Equal("Kept story", (await context.Stories.SingleAsync(token)).Title);
        Assert.Equal("1", (await context.Votes.SingleAsync(token)).CardLabel);
    }

    [Fact]
    public async Task Display_names_may_repeat_in_a_room_but_a_person_may_be_in_a_room_only_once()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        await using var context = SqlServerFixture.CreateContext(connectionString);
        var alexOne = NewUser(context, 1, "alex-one");
        var alexTwo = NewUser(context, 2, "alex-two");
        var room = NewRoom("NAME01");
        NewParticipant(room, "Alex", ParticipantRole.Facilitator, alexOne);
        NewParticipant(room, "Alex", ParticipantRole.Voter, alexTwo);
        context.Rooms.Add(room);
        await context.SaveChangesAsync(token);

        Assert.Equal(2, await context.Participants.CountAsync(p => p.DisplayName == "Alex", token));

        NewParticipant(room, "Alex again", ParticipantRole.Voter, alexTwo);
        await AssertViolatesAsync(UniqueViolations.ParticipantUserIndex, () => context.SaveChangesAsync(token));
    }

    [Fact]
    public async Task A_room_has_at_most_one_facilitator_whatever_races()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        await using var context = SqlServerFixture.CreateContext(connectionString);
        var room = NewRoom("ONEFAC");
        NewParticipant(room, "Ada", ParticipantRole.Facilitator, NewUser(context, 1, "ada"));
        NewParticipant(room, "Grace", ParticipantRole.Voter, NewUser(context, 2, "grace"));
        var other = NewRoom("ONEFAC2");
        NewParticipant(other, "Linus", ParticipantRole.Facilitator, NewUser(context, 3, "linus"));
        context.Rooms.AddRange(room, other);
        await context.SaveChangesAsync(token);

        // Promoting a second one without demoting the first is refused by the database.
        var grace = await context.Participants.SingleAsync(p => p.DisplayName == "Grace", token);
        grace.Role = ParticipantRole.Facilitator;
        await AssertViolatesAsync(UniqueViolations.FacilitatorIndex, () => context.SaveChangesAsync(token));
    }

    [Fact]
    public async Task Participants_from_before_sign_in_need_no_user_and_are_not_constrained_by_it()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        var token = TestContext.Current.CancellationToken;
        await using var context = SqlServerFixture.CreateContext(connectionString);
        var room = NewRoom("LEGACY");
        NewParticipant(room, "Ada", ParticipantRole.Facilitator, user: null);
        NewParticipant(room, "Grace", ParticipantRole.Voter, user: null);
        context.Rooms.Add(room);
        await context.SaveChangesAsync(token);

        Assert.True((await context.Rooms.SingleAsync(token)).IsArchived);
        Assert.Equal(2, await context.Participants.CountAsync(p => p.UserId == null, token));
    }

    /// <summary>Asserts the save failed because of the named SQL Server constraint or index.</summary>
    private static async Task AssertViolatesAsync(string constraintName, Func<Task> save)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(save);
        Assert.Contains(constraintName, error.InnerException?.Message, StringComparison.Ordinal);
    }

    private static Room NewRoom(string code) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = "Sprint planning",
        DeckKind = DeckKind.Fibonacci,
        TimerSecondsDefault = 0,
        Status = RoomStatus.Open,
        CreatedAt = _now,
    };

    private static Participant NewParticipant(Room room, string name, ParticipantRole role, User? user = null)
    {
        var participant = new Participant
        {
            Id = Guid.NewGuid(),
            Room = room,
            DisplayName = name,
            Role = role,
            User = user,
            JoinedAt = _now,
            LastSeenAt = _now,
        };
        room.Participants.Add(participant);
        return participant;
    }

    private static User NewUser(PlanningPokerDbContext context, long gitHubId, string login)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            GitHubUserId = gitHubId,
            Login = login,
            AvatarUrl = "https://avatars.example.test/" + login,
            MembershipState = MembershipState.Active,
            MembershipCheckedAt = _now,
            CreatedAt = _now,
            LastLoginAt = _now,
        };
        context.Users.Add(user);
        return user;
    }

    private static Story NewStory(Room room, string title)
    {
        var story = new Story
        {
            Id = Guid.NewGuid(),
            Room = room,
            Title = title,
            CreatedAt = _now,
        };
        room.Stories.Add(story);
        return story;
    }

    private static Vote NewVote(Story story, Participant participant, int round, string label, decimal? numeric)
    {
        var vote = new Vote
        {
            Id = Guid.NewGuid(),
            Story = story,
            Participant = participant,
            Round = round,
            CardLabel = label,
            NumericValue = numeric,
            SubmittedAt = _now,
        };
        story.Votes.Add(vote);
        return vote;
    }
}
