using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Infrastructure;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Tests.Rooms;

/// <summary>The real API hosted in-process against its own freshly migrated SQL Server database.</summary>
internal sealed class ApiHarness : IAsyncDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly WebApplicationFactory<Program> _factory;

    private ApiHarness(WebApplicationFactory<Program> factory, string connectionString)
    {
        _factory = factory;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static async Task<ApiHarness> StartAsync(SqlServerFixture sql, string environment = "Development")
    {
        return Start(await sql.CreateMigratedDatabaseAsync(), environment);
    }

    /// <summary>An API whose connection string points at a database that does not exist (login fails).</summary>
    public static async Task<ApiHarness> StartAgainstMissingDatabaseAsync(
        SqlServerFixture sql,
        string environment = "Production")
    {
        var builder = new SqlConnectionStringBuilder(await sql.CreateEmptyDatabaseAsync())
        {
            InitialCatalog = "pp_missing_" + Guid.NewGuid().ToString("N"),
            ConnectTimeout = 5,
        };
        return Start(builder.ConnectionString, environment);
    }

    private static ApiHarness Start(string connectionString, string environment)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"ConnectionStrings:{DependencyInjection.ConnectionStringName}"] = connectionString,
                }));
        });
        return new ApiHarness(factory, connectionString);
    }

    public HttpClient CreateClient(bool handleCookies = false, Uri? baseAddress = null)
    {
        return _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = handleCookies,
            AllowAutoRedirect = false,
            BaseAddress = baseAddress ?? new Uri("http://localhost"),
        });
    }

    public PlanningPokerDbContext CreateDbContext() => SqlServerFixture.CreateContext(ConnectionString);

    public static async Task<HttpResponseMessage> CreateRoomAsync(
        HttpClient client,
        object? body = null,
        CancellationToken cancellationToken = default)
    {
        body ??= new { name = "Sprint planning", displayName = "Ada" };
        return await client.PostAsJsonAsync("/api/rooms", body, Json, cancellationToken);
    }

    public static async Task<HttpResponseMessage> JoinAsync(
        HttpClient client,
        string code,
        object body,
        CancellationToken cancellationToken = default)
    {
        return await client.PostAsJsonAsync($"/api/rooms/{code}/join", body, Json, cancellationToken);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken = default)
    {
        var value = await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken);
        return value ?? throw new InvalidOperationException("Response body was empty.");
    }

    /// <summary>Creates a room as a new facilitator and returns its session.</summary>
    public static async Task<ParticipantSessionResponse> NewRoomAsync(
        HttpClient client,
        object? body = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await CreateRoomAsync(client, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await ReadAsync<ParticipantSessionResponse>(response, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
    }

    public async Task CloseRoomAsync(string code, CancellationToken cancellationToken)
    {
        await using var db = CreateDbContext();
        await db.Rooms.Where(r => r.Code == code).ExecuteUpdateAsync(
            s => s.SetProperty(r => r.Status, RoomStatus.Closed).SetProperty(r => r.ClosedAt, DateTimeOffset.UtcNow),
            cancellationToken);
    }
}
