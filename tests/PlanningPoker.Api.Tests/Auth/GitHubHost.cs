using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Api.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Api.Tests.Rooms;

namespace PlanningPoker.Api.Tests.Auth;

/// <summary>Fake GitHub settings. Production refuses to start without them, so tests that run in Production get these.</summary>
internal static class GitHubTestSettings
{
    private static readonly Lazy<string> _productionKey = new(() =>
    {
        using var rsa = RSA.Create(2048);
        return rsa.ExportPkcs8PrivateKeyPem();
    });

    public static Dictionary<string, string?> ForProduction() => new()
    {
        ["GitHub:Organization"] = FakeGitHub.Organization,
        ["GitHub:ClientId"] = FakeGitHub.ClientId,
        ["GitHub:ClientSecret"] = FakeGitHub.ClientSecret,
        ["GitHub:PrivateKey"] = _productionKey.Value,
    };
}

internal sealed record SignInAttempt(HttpClient Client, HttpResponseMessage Callback, Uri AuthorizeUrl, string Code, string State) : IDisposable
{
    public Uri? Location => Callback.Headers.Location;

    public IReadOnlyList<string> SetCookies =>
        Callback.Headers.TryGetValues("Set-Cookie", out var values) ? [.. values] : [];

    public void Dispose()
    {
        Callback.Dispose();
        Client.Dispose();
    }
}

/// <summary>The real API (real SQL Server) wired to a <see cref="FakeGitHub"/>: no request leaves the process.</summary>
internal sealed class GitHubHost : IAsyncDisposable
{
    private GitHubHost(ApiHarness api, FakeGitHub github, ManualTimeProvider? clock)
    {
        Api = api;
        GitHub = github;
        Clock = clock;
    }

    public ApiHarness Api { get; }

    public FakeGitHub GitHub { get; }

    public ManualTimeProvider? Clock { get; }

    public static async Task<GitHubHost> StartAsync(
        SqlServerFixture sql,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool manualClock = false,
        bool withPrivateKey = true,
        Action<IServiceCollection>? services = null)
    {
        var clock = manualClock ? new ManualTimeProvider(DateTimeOffset.UtcNow) : null;
        var github = new FakeGitHub(clock);
        var values = new Dictionary<string, string?>
        {
            ["GitHub:Organization"] = FakeGitHub.Organization,
            ["GitHub:ClientId"] = FakeGitHub.ClientId,
            ["GitHub:ClientSecret"] = FakeGitHub.ClientSecret,
            ["GitHub:AuthorizeEndpoint"] = new Uri(FakeGitHub.Origin, "login/oauth/authorize").AbsoluteUri,
            ["GitHub:TokenEndpoint"] = new Uri(FakeGitHub.Origin, "login/oauth/access_token").AbsoluteUri,
            ["GitHub:ApiBaseUrl"] = FakeGitHub.Origin.AbsoluteUri,
        };
        if (withPrivateKey)
        {
            values["GitHub:PrivateKey"] = github.PrivateKeyPem;
        }

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            values[key] = value;
        }

        var api = await ApiHarness.StartAsync(sql, settings: values, configure: builder =>
            builder.ConfigureTestServices(collection =>
            {
                collection.Configure<OAuthOptions>(AuthSetup.GitHubScheme, options => options.BackchannelHttpHandler = github.AsHandler());
                collection.AddHttpClient(GitHubApiClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(github.AsHandler);
                if (clock is not null)
                {
                    collection.AddSingleton<TimeProvider>(clock);
                }

                services?.Invoke(collection);
            }));
        return new GitHubHost(api, github, clock);
    }

    /// <summary>Walks the browser flow without a browser: start, "approve on GitHub", callback. The client keeps its cookies.</summary>
    public async Task<SignInAttempt> SignInAsync(
        string login,
        string returnUrl = "/",
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        client ??= Api.CreateClient(handleCookies: true);
        var start = await client.GetAsync(new Uri($"/api/auth/github/login?returnUrl={Uri.EscapeDataString(returnUrl)}", UriKind.Relative), cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var authorize = start.Headers.Location!;
        var query = ParseQuery(authorize);
        var code = GitHub.IssueCode(login, query["code_challenge"]);
        var callback = await client.GetAsync(
            new Uri($"/api/auth/github/callback?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(query["state"])}", UriKind.Relative),
            cancellationToken);
        start.Dispose();
        return new SignInAttempt(client, callback, authorize, code, query["state"]);
    }

    public static Dictionary<string, string> ParseQuery(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(
                pair => Uri.UnescapeDataString(pair[0]),
                pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty,
                StringComparer.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        await Api.DisposeAsync();
        GitHub.Dispose();
    }

    public static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
