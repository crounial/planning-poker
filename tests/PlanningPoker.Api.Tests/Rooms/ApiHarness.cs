using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Auth;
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

    public IServiceProvider Services => _factory.Services;

    public static async Task<ApiHarness> StartAsync(
        SqlServerFixture sql,
        string environment = "Development",
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IWebHostBuilder>? configure = null)
    {
        return Start(await sql.CreateMigratedDatabaseAsync(), environment, settings, configure);
    }

    /// <summary>An API whose connection string points at a database that does not exist (login fails).</summary>
    public static async Task<ApiHarness> StartAgainstMissingDatabaseAsync(
        SqlServerFixture sql,
        string environment = "Production",
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var builder = new SqlConnectionStringBuilder(await sql.CreateEmptyDatabaseAsync())
        {
            InitialCatalog = "pp_missing_" + Guid.NewGuid().ToString("N"),
            ConnectTimeout = 5,
        };
        return Start(builder.ConnectionString, environment, settings);
    }

    /// <summary>A second API process-in-miniature over a database that already exists (for restart behaviour).</summary>
    public static ApiHarness StartOn(string connectionString, string environment = "Development")
    {
        return Start(connectionString, environment);
    }

    private static ApiHarness Start(
        string connectionString,
        string environment,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IWebHostBuilder>? configure = null)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            // Tests create many hosts; watching appsettings with inotify quickly hits the user limit.
            builder.UseSetting("hostBuilder:reloadConfigOnChange", "false");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                // Tests talk plain HTTP to an in-process server, so the production HTTPS switch starts off.
                var values = new Dictionary<string, string?>
                {
                    [$"ConnectionStrings:{DependencyInjection.ConnectionStringName}"] = connectionString,
                    ["Security:RequireHttps"] = "false",
                };
                if (environment == "Production")
                {
                    // Production refuses to start without a complete GitHub setup; give it fake values.
                    foreach (var (key, value) in GitHubTestSettings.ForProduction())
                    {
                        values[key] = value;
                    }
                }

                foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
                {
                    values[key] = value;
                }

                configuration.AddInMemoryCollection(values);
            });
            configure?.Invoke(builder);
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

    /// <summary>
    /// A hub client for <c>/hubs/room</c> that talks to the in-process server. The credential is sent the way a
    /// browser (cookie) or another client (bearer) would; pass null to connect without one.
    /// </summary>
    public HubConnection CreateHubConnection(
        string code,
        string? token,
        HttpTransportType transport = HttpTransportType.LongPolling,
        bool bearer = false)
    {
        var server = _factory.Server;
        (string Name, string Value)? credential = token is null
            ? null
            : bearer ? ("Authorization", $"Bearer {token}") : ("Cookie", $"pp_{code}={token}");
        return new HubConnectionBuilder()
            .WithUrl(
                new Uri(server.BaseAddress, $"/hubs/room?room={code}"),
                options =>
                {
                    options.Transports = transport;
                    options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                    options.WebSocketFactory = (context, cancellationToken) =>
                    {
                        var socketClient = server.CreateWebSocketClient();
                        socketClient.ConfigureRequest = request =>
                        {
                            if (credential is { } header)
                            {
                                request.Headers[header.Name] = header.Value;
                            }
                        };
                        return new ValueTask<System.Net.WebSockets.WebSocket>(
                            socketClient.ConnectAsync(context.Uri, cancellationToken));
                    };
                    if (credential is { } header)
                    {
                        options.Headers[header.Name] = header.Value;
                    }
                })
            .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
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

    /// <summary>A client that acts as one participant, sending their token as a bearer credential.</summary>
    public HttpClient CreateClientFor(ParticipantSessionResponse session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.Token);
        return client;
    }

    public static Task<HttpResponseMessage> VoteAsync(
        HttpClient client,
        string code,
        string? card,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsJsonAsync($"/api/rooms/{code}/votes", new { card }, Json, cancellationToken);
    }

    public static Task<HttpResponseMessage> RevealAsync(HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/reveal", content: null, cancellationToken);
    }

    public static Task<HttpResponseMessage> RevoteAsync(HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/revote", content: null, cancellationToken);
    }

    public static Task<HttpResponseMessage> ChangeDeckAsync(
        HttpClient client,
        string code,
        object body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PutAsJsonAsync($"/api/rooms/{code}/deck", body, Json, cancellationToken);
    }

    public static Task<HttpResponseMessage> AddStoryAsync(
        HttpClient client, string code, object body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsJsonAsync($"/api/rooms/{code}/stories", body, Json, cancellationToken);
    }

    public static Task<HttpResponseMessage> EditStoryAsync(
        HttpClient client, string code, Guid storyId, object body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PatchAsJsonAsync($"/api/rooms/{code}/stories/{storyId}", body, Json, cancellationToken);
    }

    public static Task<HttpResponseMessage> ReorderStoriesAsync(
        HttpClient client, string code, object body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PutAsJsonAsync($"/api/rooms/{code}/stories/order", body, Json, cancellationToken);
    }

    public static Task<HttpResponseMessage> SelectStoryAsync(
        HttpClient client, string code, Guid storyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/stories/{storyId}/select", content: null, cancellationToken);
    }

    public static Task<HttpResponseMessage> SkipStoryAsync(
        HttpClient client, string code, Guid storyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/stories/{storyId}/skip", content: null, cancellationToken);
    }

    public static Task<HttpResponseMessage> DeleteStoryAsync(
        HttpClient client, string code, Guid storyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.DeleteAsync($"/api/rooms/{code}/stories/{storyId}", cancellationToken);
    }

    public static Task<HttpResponseMessage> ListStoriesAsync(
        HttpClient client, string code, string query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.GetAsync($"/api/rooms/{code}/stories{query}", cancellationToken);
    }

    public static Task<HttpResponseMessage> ClearVotesAsync(HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/clear-votes", content: null, cancellationToken);
    }

    public static Task<HttpResponseMessage> StartTimerAsync(
        HttpClient client, string code, object? body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsJsonAsync($"/api/rooms/{code}/timer/start", body ?? new { }, Json, cancellationToken);
    }

    public static Task<HttpResponseMessage> PauseTimerAsync(
        HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/timer/pause", content: null, cancellationToken);
    }

    public static Task<HttpResponseMessage> ResetTimerAsync(
        HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/timer/reset", content: null, cancellationToken);
    }

    public static Task<HttpResponseMessage> GetHistoryAsync(
        HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.GetAsync($"/api/rooms/{code}/history", cancellationToken);
    }

    public static Task<HttpResponseMessage> ExportJsonAsync(
        HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.GetAsync($"/api/rooms/{code}/export.json", cancellationToken);
    }

    public static Task<HttpResponseMessage> ExportCsvAsync(
        HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.GetAsync($"/api/rooms/{code}/export.csv", cancellationToken);
    }

    public static Task<HttpResponseMessage> CloseRoomHttpAsync(
        HttpClient client, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsync($"/api/rooms/{code}/close", content: null, cancellationToken);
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
