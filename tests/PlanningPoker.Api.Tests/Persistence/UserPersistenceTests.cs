using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Users;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Tests.Persistence;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class UserPersistenceTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static User NewUser(long gitHubId, string login) => new()
    {
        Id = Guid.NewGuid(),
        GitHubUserId = gitHubId,
        Login = login,
        Name = "Ada Lovelace",
        AvatarUrl = "https://avatars.githubusercontent.com/u/1?v=4",
        OrgRole = OrgRole.Admin,
        MembershipState = MembershipState.Active,
        MembershipCheckedAt = DateTimeOffset.UtcNow,
        CreatedAt = DateTimeOffset.UtcNow,
        LastLoginAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task A_user_round_trips_and_enums_are_stored_as_readable_text()
    {
        var connection = await sql.CreateMigratedDatabaseAsync();
        var user = NewUser(42, "ada");
        await using (var write = SqlServerFixture.CreateContext(connection))
        {
            write.Users.Add(user);
            await write.SaveChangesAsync(Token);
        }

        await using var read = SqlServerFixture.CreateContext(connection);
        var loaded = await read.Users.SingleAsync(Token);
        Assert.Equal(42, loaded.GitHubUserId);
        Assert.Equal(OrgRole.Admin, loaded.OrgRole);
        Assert.Equal("Ada Lovelace", loaded.DisplayName);

        await using var raw = new SqlConnection(connection);
        await raw.OpenAsync(Token);
        await using var command = new SqlCommand("SELECT OrgRole + '/' + MembershipState FROM Users", raw);
        Assert.Equal("Admin/Active", await command.ExecuteScalarAsync(Token));
    }

    [Fact]
    public async Task One_GitHub_account_is_one_user()
    {
        var connection = await sql.CreateMigratedDatabaseAsync();
        await using var context = SqlServerFixture.CreateContext(connection);
        context.Users.Add(NewUser(42, "ada"));
        await context.SaveChangesAsync(Token);
        context.Users.Add(NewUser(42, "ada-again"));

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Token));

        Assert.True(UniqueViolations.IsViolationOf(failure, UniqueViolations.UserGitHubIdIndex));
    }

    [Fact]
    public async Task The_users_table_has_no_column_that_could_hold_a_token_or_secret()
    {
        var connection = await sql.CreateMigratedDatabaseAsync();
        await using var raw = new SqlConnection(connection);
        await raw.OpenAsync(Token);
        await using var command = new SqlCommand("SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Users'", raw);
        var columns = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(Token))
        {
            while (await reader.ReadAsync(Token))
            {
                columns.Add(reader.GetString(0));
            }
        }

        Assert.NotEmpty(columns);
        Assert.DoesNotContain(columns, c =>
            c.Contains("token", StringComparison.OrdinalIgnoreCase)
            || c.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || c.Contains("key", StringComparison.OrdinalIgnoreCase)
            || c.Contains("email", StringComparison.OrdinalIgnoreCase));
    }
}
