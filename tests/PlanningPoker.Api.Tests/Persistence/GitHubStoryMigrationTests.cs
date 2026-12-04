using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Persistence;

/// <summary>Stories typed in before GitHub issues existed survive the migration, and one issue can be in a room once.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class GitHubStoryMigrationTests(SqlServerFixture sql)
{
    private const string BeforeGitHubStories = "20261204172456_AddIdentityToRooms";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly Guid _room = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _story = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private async Task<string> DatabaseBeforeAsync()
    {
        var connectionString = await sql.CreateEmptyDatabaseAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);
        await context.GetService<IMigrator>().MigrateAsync(BeforeGitHubStories, Token);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO Rooms (Id, Code, Name, DeckKind, Status, CreatedAt, TimerStatus, TimerDurationSeconds, TimerSecondsDefault)
            VALUES ('{_room}', 'BEFORE', N'Old sprint', 'Fibonacci', 'Open', SYSDATETIMEOFFSET(), 'Idle', 0, 0);
            INSERT INTO Stories (Id, RoomId, Title, ExternalKey, Status, SortOrder, CurrentRound, CreatedAt)
            VALUES ('{_story}', '{_room}', N'Typed in', N'PROJ-1', 'Pending', 1, 1, SYSDATETIMEOFFSET());
            """;
        await command.ExecuteNonQueryAsync(Token);
        return connectionString;
    }

    [Fact]
    public async Task Existing_stories_become_typed_in_stories_with_no_github_copy()
    {
        var connectionString = await DatabaseBeforeAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);

        await context.Database.MigrateAsync(Token);

        var story = await context.Stories.AsNoTracking().SingleAsync(s => s.Id == _story, Token);
        Assert.Equal("Typed in", story.Title);
        Assert.Equal("PROJ-1", story.ExternalKey);
        Assert.Equal(StorySource.Manual, story.Source);
        Assert.False(story.HasBody);
        Assert.Equal(0, story.BodyVersion);
        Assert.False(story.BodyTruncated);
        Assert.Null(story.GitHubIssueId);
        Assert.Null(story.FetchStatus);
        Assert.Null(story.FetchedAt);
        Assert.Empty(await context.StoryBodies.ToListAsync(Token));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task One_issue_can_be_in_a_room_once_while_typed_in_stories_are_unlimited()
    {
        var connectionString = await DatabaseBeforeAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);
        await context.Database.MigrateAsync(Token);

        context.Stories.AddRange(Typed(2), Typed(3), Issue(4, 900_001));
        await context.SaveChangesAsync(Token);

        context.Stories.Add(Issue(5, 900_001));
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Token));
        Assert.Contains("IX_Stories_RoomId_GitHubIssueId", duplicate.InnerException!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_a_story_deletes_its_body()
    {
        var connectionString = await DatabaseBeforeAsync();
        await using var context = SqlServerFixture.CreateContext(connectionString);
        await context.Database.MigrateAsync(Token);
        var issue = Issue(2, 900_002);
        context.Stories.Add(issue);
        context.StoryBodies.Add(new StoryBody { StoryId = issue.Id, Html = "<p>x</p>" });
        await context.SaveChangesAsync(Token);

        await context.Stories.Where(s => s.Id == issue.Id).ExecuteDeleteAsync(Token);

        Assert.Empty(await context.StoryBodies.ToListAsync(Token));
    }

    private static Story Typed(int order) => new()
    {
        Id = Guid.CreateVersion7(),
        RoomId = _room,
        Title = $"Typed {order}",
        SortOrder = order,
        CurrentRound = 1,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static Story Issue(int order, long issueId) => new()
    {
        Id = Guid.CreateVersion7(),
        RoomId = _room,
        Title = $"Issue {order}",
        SortOrder = order,
        CurrentRound = 1,
        CreatedAt = DateTimeOffset.UtcNow,
        Source = StorySource.GitHubIssue,
        GitHubIssueId = issueId,
        GitHubOwner = "fake-org",
        GitHubRepo = "app",
        IssueNumber = order,
    };
}
