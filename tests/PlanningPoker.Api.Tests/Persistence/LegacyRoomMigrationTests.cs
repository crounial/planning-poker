using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Persistence;

/// <summary>Rooms made before sign-in existed survive the identity migration, as archived rooms.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class LegacyRoomMigrationTests(SqlServerFixture sql)
{
    private const string BeforeIdentity = "20261204163705_AddUsers";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly Guid _room = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _ada = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid _grace = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private async Task<string> LegacyDatabaseAsync()
    {
        var connectionString = await sql.CreateEmptyDatabaseAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);
        await context.GetService<IMigrator>().MigrateAsync(BeforeIdentity, Token);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO Rooms (Id, Code, Name, DeckKind, Status, CreatedAt, TimerStatus, TimerDurationSeconds, TimerSecondsDefault)
            VALUES ('{_room}', 'LEGACY', N'Old sprint', 'Fibonacci', 'Open', SYSDATETIMEOFFSET(), 'Idle', 0, 0);
            INSERT INTO Participants (Id, RoomId, DisplayName, Role, IsConnected, JoinedAt, LastSeenAt, TokenHash)
            VALUES ('{_ada}', '{_room}', N'Ada', 'Facilitator', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), REPLICATE('a', 64)),
                   ('{_grace}', '{_room}', N'Grace', 'Voter', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), REPLICATE('b', 64));
            UPDATE Rooms SET FacilitatorParticipantId = '{_ada}' WHERE Id = '{_room}';
            INSERT INTO Stories (Id, RoomId, Title, Status, SortOrder, CurrentRound, CreatedAt)
            VALUES (NEWID(), '{_room}', N'Old story', 'Pending', 1, 1, SYSDATETIMEOFFSET());
            """;
        await command.ExecuteNonQueryAsync(Token);
        return connectionString;
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sqlText)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return (T)(await command.ExecuteScalarAsync(Token))!;
    }

    [Fact]
    public async Task Legacy_rooms_keep_their_data_and_read_as_archived()
    {
        var connectionString = await LegacyDatabaseAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);

        await context.Database.MigrateAsync(Token);

        var room = await context.Rooms.Include(r => r.Participants).Include(r => r.Stories).SingleAsync(Token);
        Assert.Equal("LEGACY", room.Code);
        Assert.Equal("Old sprint", room.Name);
        Assert.Equal(_ada, room.FacilitatorParticipantId);
        Assert.Null(room.CreatedByUserId);
        Assert.True(room.IsArchived);
        Assert.Equal(["Ada", "Grace"], room.Participants.Select(p => p.DisplayName).Order());
        Assert.All(room.Participants, p => Assert.Null(p.UserId));
        Assert.Single(room.Stories);
        Assert.Empty(await context.FacilitatorChanges.ToListAsync(Token));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task The_token_column_is_gone_and_the_new_unique_indexes_are_in_place()
    {
        var connectionString = await LegacyDatabaseAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);

        await context.Database.MigrateAsync(Token);

        Assert.Equal(0, await ScalarAsync<int>(connectionString, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Participants') AND name = 'TokenHash'"));
        Assert.Equal(1, await ScalarAsync<int>(connectionString, "SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_Participants_RoomId_Facilitator' AND is_unique = 1 AND filter_definition IS NOT NULL"));
        Assert.Equal(1, await ScalarAsync<int>(connectionString, "SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_Participants_RoomId_UserId' AND is_unique = 1 AND filter_definition IS NOT NULL"));
        // Two people with one name are fine now: the login tells them apart.
        await using var check = SqlServerFixture.CreateContext(connectionString);
        check.Participants.Add(new Participant
        {
            Id = Guid.NewGuid(),
            RoomId = _room,
            DisplayName = "Ada",
            Role = ParticipantRole.Voter,
            JoinedAt = DateTimeOffset.UtcNow,
            LastSeenAt = DateTimeOffset.UtcNow,
        });
        await check.SaveChangesAsync(Token);
    }

    [Fact]
    public async Task Going_back_restores_a_token_column_so_the_old_schema_still_loads()
    {
        var connectionString = await LegacyDatabaseAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);
        await context.Database.MigrateAsync(Token);

        await context.GetService<IMigrator>().MigrateAsync(BeforeIdentity, Token);

        Assert.Equal(1, await ScalarAsync<int>(connectionString, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Participants') AND name = 'TokenHash'"));
        Assert.Equal(2, await ScalarAsync<int>(connectionString, "SELECT COUNT(DISTINCT TokenHash) FROM Participants"));
    }
}
