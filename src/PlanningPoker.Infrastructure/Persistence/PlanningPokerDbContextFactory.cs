using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace PlanningPoker.Infrastructure.Persistence;

/// <summary>
/// Used only by the EF Core command-line tools (<c>dotnet ef</c>). Reads the connection string from the
/// API project's user secrets or the <c>ConnectionStrings__PlanningPoker</c> environment variable. With
/// neither set, it configures the SQL Server provider without a connection, which is enough for
/// <c>dotnet ef migrations add</c> (it never connects to a database).
/// </summary>
internal sealed class PlanningPokerDbContextFactory : IDesignTimeDbContextFactory<PlanningPokerDbContext>
{
    // Must match UserSecretsId in PlanningPoker.Api.csproj. It is an identifier, not a secret.
    internal const string ApiUserSecretsId = "c910172d-e546-41a4-8faf-4eb5f27e8ebc";

    public PlanningPokerDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(ApiUserSecretsId)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString(DependencyInjection.ConnectionStringName);

        var builder = new DbContextOptionsBuilder<PlanningPokerDbContext>();
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            builder.UseSqlServer();
        }
        else
        {
            builder.UseSqlServer(connectionString);
        }

        return new PlanningPokerDbContext(builder.Options);
    }
}
