using System.Reflection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.UserSecrets;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Infrastructure;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Tests.Persistence;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class DatabaseWiringTests(SqlServerFixture sql)
{
    [Fact]
    public void Design_time_factory_reads_the_same_user_secrets_as_the_api()
    {
        var apiSecretsId = typeof(Program).Assembly.GetCustomAttribute<UserSecretsIdAttribute>()?.UserSecretsId;

        Assert.Equal(PlanningPokerDbContextFactory.ApiUserSecretsId, apiSecretsId);
    }

    [Fact]
    public async Task Api_uses_the_configured_connection_string()
    {
        var connectionString = await sql.CreateMigratedDatabaseAsync();
        await using var factory = CreateFactory(connectionString);

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<PlanningPokerDbContext>();

        Assert.Equal(0, await context.Rooms.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Missing_connection_string_gives_a_clear_error_only_when_the_database_is_used()
    {
        await using var factory = CreateFactory(connectionString: string.Empty);

        // The host still starts (the health endpoint does not need a database)...
        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/api/health", TestContext.Current.CancellationToken);
        Assert.True(health.IsSuccessStatusCode);

        // ...but asking for the DbContext explains what is missing.
        using var scope = factory.Services.CreateScope();
        var error = Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<PlanningPokerDbContext>().Rooms.ToList());
        Assert.Contains("ConnectionStrings__PlanningPoker", error.Message, StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> CreateFactory(string connectionString)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"ConnectionStrings:{DependencyInjection.ConnectionStringName}"] = connectionString,
                })));
    }
}
