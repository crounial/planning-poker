using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Api.Auth;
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

    private ApiHarness(
        WebApplicationFactory<Program> factory,
        string connectionString,
        FakeGitHub? github,
        ManualTimeProvider? clock)
    {
        _factory = factory;
        ConnectionString = connectionString;
        GitHub = github;
        Clock = clock;
    }

    /// <summary>The fake GitHub every Development host is wired to. Null for Production hosts (they only get fake settings).</summary>
    public FakeGitHub? GitHub { get; }

    public ManualTimeProvider? Clock { get; }

    public string ConnectionString { get; }

    public IServiceProvider Services => _factory.Services;

    public static async Task<ApiHarness> StartAsync(
        SqlServerFixture sql,
        string environment = "Development",
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IWebHostBuilder>? configure = null,
        bool manualClock = false,
        bool withPrivateKey = true,
        Action<IServiceCollection>? services = null,
        bool? fakeGitHub = null)
    {
        ArgumentNullException.ThrowIfNull(sql);
        return Start(
            await sql.CreateMigratedDatabaseAsync(),
            environment,
            settings,
            configure,
            manualClock,
            withPrivateKey,
            services,
            fakeGitHub ?? environment == "Development");
    }

    /// <summary>Takes this host's database offline, as if it had gone away after people signed in.</summary>
    public async Task TakeDatabaseOfflineAsync(CancellationToken cancellationToken)
    {
        var master = new SqlConnectionStringBuilder(ConnectionString);
        var name = master.InitialCatalog;
        master.InitialCatalog = "master";
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"ALTER DATABASE [{name}] SET OFFLINE WITH ROLLBACK IMMEDIATE";
        await command.ExecuteNonQueryAsync(cancellationToken);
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
        return Start(connectionString, environment, fakeGitHub: environment == "Development");
    }

    private static ApiHarness Start(
        string connectionString,
        string environment,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IWebHostBuilder>? configure = null,
        bool manualClock = false,
        bool withPrivateKey = true,
        Action<IServiceCollection>? services = null,
        bool fakeGitHub = false)
    {
        // Rooms need a signed-in person, so every Development host talks to its own fake GitHub (nothing leaves the
        // process). Production hosts only get placeholder settings: their tests are about start-up and headers.
        var clock = manualClock ? new ManualTimeProvider(DateTimeOffset.UtcNow) : null;
        var github = fakeGitHub ? new FakeGitHub(clock) : null;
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
                if (environment == "Production" && !fakeGitHub)
                {
                    // Production refuses to start without a complete GitHub setup; give it fake values.
                    foreach (var (key, value) in GitHubTestSettings.ForProduction())
                    {
                        values[key] = value;
                    }
                }

                if (github is not null)
                {
                    values["GitHub:Organization"] = FakeGitHub.Organization;
                    values["GitHub:ClientId"] = FakeGitHub.ClientId;
                    values["GitHub:ClientSecret"] = FakeGitHub.ClientSecret;
                    values["GitHub:AuthorizeEndpoint"] = new Uri(FakeGitHub.Origin, "login/oauth/authorize").AbsoluteUri;
                    values["GitHub:TokenEndpoint"] = new Uri(FakeGitHub.Origin, "login/oauth/access_token").AbsoluteUri;
                    values["GitHub:ApiBaseUrl"] = FakeGitHub.Origin.AbsoluteUri;
                    if (withPrivateKey)
                    {
                        values["GitHub:PrivateKey"] = github.PrivateKeyPem;
                    }
                }

                foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
                {
                    values[key] = value;
                }

                configuration.AddInMemoryCollection(values);
            });
            if (github is not null)
            {
                builder.ConfigureTestServices(collection =>
                {
                    collection.Configure<OAuthOptions>(AuthSetup.GitHubScheme, options => options.BackchannelHttpHandler = github.AsHandler());
                    collection.AddHttpClient(GitHubApiClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(github.AsHandler);
                    if (clock is not null)
                    {
                        collection.AddSingleton<TimeProvider>(clock);
                    }

                    services?.Invoke(collection);
                });
            }

            configure?.Invoke(builder);
        });
        return new ApiHarness(factory, connectionString, github, clock);
    }

    /// <summary>Walks the browser flow without a browser: start, "approve on GitHub", callback. The client keeps its cookies.</summary>
    public async Task<SignInAttempt> SignInAsync(
        string login,
        string returnUrl = "/",
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        client ??= CreateClient(handleCookies: true);
        var start = await client.GetAsync(new Uri($"/api/auth/github/login?returnUrl={Uri.EscapeDataString(returnUrl)}", UriKind.Relative), cancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.Redirect, start.StatusCode);
        var authorize = start.Headers.Location!;
        var query = GitHubHost.ParseQuery(authorize);
        var code = GitHub!.IssueCode(login, query["code_challenge"]);
        var callback = await client.GetAsync(
            new Uri($"/api/auth/github/callback?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative),
            cancellationToken);
        start.Dispose();
        return new SignInAttempt(client, callback, authorize, code, query["state"]);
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
    /// A client for one signed-in person, named as GitHub names them (so <paramref name="name"/> is also what rooms
    /// call them). It signs in with the fake GitHub on its first request, keeps its cookies, and sends the
    /// anti-forgery header on every unsafe call, as the browser app does.
    /// </summary>
    public UserClient CreateUser(string name, Uri? baseAddress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var login = name.Trim().ToLowerInvariant().Replace(' ', '-');
        GitHub!.EnsureUser(login, name.Trim());
        return NewUserClient(login, baseAddress);
    }

    /// <summary>A client signed in as an account that already exists (its profile name is left as it is).</summary>
    public UserClient CreateSignedInAs(string login)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        return NewUserClient(login);
    }

    /// <summary>A client for the person behind <paramref name="session"/> (a fresh sign-in as the same GitHub account).</summary>
    public UserClient CreateClientFor(ParticipantSessionResponse session)
    {
        ArgumentNullException.ThrowIfNull(session);
        using var db = CreateDbContext();
        var login = db.Participants
            .Where(p => p.Id == session.ParticipantId)
            .Select(p => p.User!.Login)
            .Single();
        return NewUserClient(login);
    }

    /// <summary>A client with cookies and the anti-forgery header but no sign-in.</summary>
    public UserClient CreateSignedOutClient() => NewUserClient(login: null);

    private UserClient NewUserClient(string? login, Uri? address = null)
    {
        var baseAddress = address ?? new Uri("http://localhost");
        var cookies = new System.Net.CookieContainer();
        var session = new SessionHandler(GitHub, login, baseAddress)
        {
            InnerHandler = new CookieContainerHandler(cookies) { InnerHandler = _factory.Server.CreateHandler() },
        };
        return new UserClient(session, cookies, baseAddress);
    }

    /// <summary>
    /// A hub client for <c>/hubs/room</c> that talks to the in-process server as the person behind
    /// <paramref name="session"/> (their session cookie is sent); pass null to connect without one.
    /// </summary>
    public HubConnection CreateHubConnection(
        string code,
        ParticipantSessionResponse? session,
        HttpTransportType transport = HttpTransportType.LongPolling)
    {
        return CreateHubConnection(code, session is null ? null : CreateClientFor(session), transport);
    }

    /// <summary>A hub client acting as the given signed-in person.</summary>
    public HubConnection CreateHubConnection(
        string code,
        UserClient? user,
        HttpTransportType transport = HttpTransportType.LongPolling)
    {
        var server = _factory.Server;
        return new HubConnectionBuilder()
            .WithUrl(
                new Uri(server.BaseAddress, $"/hubs/room?room={code}"),
                options =>
                {
                    options.Transports = transport;
                    options.HttpMessageHandlerFactory = _ => new CookieAttachingHandler(user, server.CreateHandler());
                    options.WebSocketFactory = async (context, cancellationToken) =>
                    {
                        if (user is not null)
                        {
                            await user.EnsureReadyAsync(cancellationToken);
                        }

                        var socketClient = server.CreateWebSocketClient();
                        socketClient.ConfigureRequest = request =>
                        {
                            if (user?.CookieHeader is { Length: > 0 } cookie)
                            {
                                request.Headers["Cookie"] = cookie;
                            }
                        };
                        return await socketClient.ConnectAsync(context.Uri, cancellationToken);
                    };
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
        body ??= new { name = "Sprint planning" };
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

    /// <summary>Creates a room as the signed-in caller (the facilitator) and returns their participant.</summary>
    public static async Task<ParticipantSessionResponse> NewRoomAsync(
        HttpClient client,
        object? body = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await CreateRoomAsync(client, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await ReadAsync<ParticipantSessionResponse>(response, cancellationToken);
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
        GitHub?.Dispose();
    }

    public async Task CloseRoomAsync(string code, CancellationToken cancellationToken)
    {
        await using var db = CreateDbContext();
        await db.Rooms.Where(r => r.Code == code).ExecuteUpdateAsync(
            s => s.SetProperty(r => r.Status, RoomStatus.Closed).SetProperty(r => r.ClosedAt, DateTimeOffset.UtcNow),
            cancellationToken);
    }
}

/// <summary>One signed-in person's HTTP client (see <see cref="ApiHarness.CreateUser"/>).</summary>
internal sealed class UserClient : HttpClient
{
    private readonly SessionHandler _session;
    private readonly System.Net.CookieContainer _cookies;
    private readonly Uri _baseAddress;

    public UserClient(SessionHandler session, System.Net.CookieContainer cookies, Uri baseAddress)
        : base(session)
    {
        _session = session;
        _cookies = cookies;
        _baseAddress = baseAddress;
        BaseAddress = baseAddress;
    }

    /// <summary>The Cookie header this person's browser would send now.</summary>
    public string CookieHeader => _cookies.GetCookieHeader(_baseAddress);

    /// <summary>Signs in (if not yet) so <see cref="CookieHeader"/> is complete.</summary>
    public Task EnsureReadyAsync(CancellationToken cancellationToken) => _session.EnsureAsync(cancellationToken);

    /// <summary>The anti-forgery token this client sends, for tests that build raw requests.</summary>
    public string? CsrfToken => _session.CsrfToken;
}

/// <summary>Signs in on first use and adds the anti-forgery header to unsafe requests.</summary>
internal sealed class SessionHandler(FakeGitHub? github, string? login, Uri baseAddress) : DelegatingHandler
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _ready;

    public string? CsrfToken { get; private set; }

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (_ready)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_ready)
            {
                return;
            }

            if (login is not null)
            {
                await SignInAsync(cancellationToken);
            }

            using var me = await base.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(baseAddress, "/api/auth/me")), cancellationToken);
            CsrfToken = me.Headers.TryGetValues("Set-Cookie", out var cookies)
                ? cookies.Select(c => c.Split(';')[0]).FirstOrDefault(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal))?["XSRF-TOKEN=".Length..]
                : null;
            _ready = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureAsync(cancellationToken);
        if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Head && CsrfToken is not null
            && !request.Headers.Contains(AuthSetup.CsrfHeaderName))
        {
            request.Headers.Add(AuthSetup.CsrfHeaderName, CsrfToken);
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        using var start = await base.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, new Uri(baseAddress, "/api/auth/github/login?returnUrl=%2F")),
            cancellationToken);
        var authorize = start.Headers.Location ?? throw new InvalidOperationException("Sign-in did not redirect to GitHub.");
        var query = GitHubHost.ParseQuery(authorize);
        var code = github!.IssueCode(login!, query["code_challenge"]);
        using var callback = await base.SendAsync(
            new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(baseAddress, $"/api/auth/github/callback?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(query["state"])}")),
            cancellationToken);
        if (callback.StatusCode != System.Net.HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Sign-in as {login} ended with {(int)callback.StatusCode}.");
        }
    }
}

/// <summary>Adds the person's current session cookie to every request of a hub connection that goes over HTTP.</summary>
internal sealed class CookieAttachingHandler(UserClient? user, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (user is not null)
        {
            await user.EnsureReadyAsync(cancellationToken);
            if (user.CookieHeader is { Length: > 0 } cookie)
            {
                request.Headers.Remove("Cookie");
                request.Headers.Add("Cookie", cookie);
            }
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
