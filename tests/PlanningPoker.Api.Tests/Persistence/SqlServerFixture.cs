using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Infrastructure.Persistence;
using Testcontainers.MsSql;

namespace PlanningPoker.Api.Tests.Persistence;

/// <summary>
/// Starts one official SQL Server 2025 container for the whole test run (the same engine family as
/// Azure SQL Database) and hands each test its own freshly migrated database. Requires a container runtime (Podman or Docker); see README.md.
/// The container password is generated per run and never written anywhere.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    // Keep in step with compose.yaml. Fully qualified so Podman never has to guess the registry.
    internal const string Image = "mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image)
        .WithPassword("Pw1!" + Guid.NewGuid().ToString("N"))
        .WithEnvironment("ACCEPT_EULA", "Y") // accepts the SQL Server Developer license for the test container
        .Build();

    // Dozens of tests create and migrate a database at the same time on one small container. Under load that used to hit
    // the 30 second command timeout, so migrations are queued three at a time and every command may take two minutes.
    private static readonly TimeSpan _commandTimeout = TimeSpan.FromMinutes(2);
    private static readonly SemaphoreSlim _migrations = new(3);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
    }

    /// <summary>Connection string for a new, empty database with a unique name. Not migrated.</summary>
    public async Task<string> CreateEmptyDatabaseAsync()
    {
        var name = "pp_" + Guid.NewGuid().ToString("N");

        var master = new SqlConnectionStringBuilder(_container.GetConnectionString());
        await using (var connection = new SqlConnection(master.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandTimeout = (int)_commandTimeout.TotalSeconds;
            command.CommandText = string.Create(CultureInfo.InvariantCulture, $"CREATE DATABASE [{name}]");
            await command.ExecuteNonQueryAsync();
        }

        master.InitialCatalog = name;
        return master.ConnectionString;
    }

    public static PlanningPokerDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<PlanningPokerDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout((int)_commandTimeout.TotalSeconds))
            .Options;
        return new PlanningPokerDbContext(options);
    }

    /// <summary>Creates a new database and applies all migrations. Returns its connection string.</summary>
    public async Task<string> CreateMigratedDatabaseAsync()
    {
        await _migrations.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            var connectionString = await CreateEmptyDatabaseAsync();
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync();
            return connectionString;
        }
        finally
        {
            _migrations.Release();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollectionDefinition : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}
