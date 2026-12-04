using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PlanningPoker.Api.Tests.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Api.Tests.Rooms;

namespace PlanningPoker.Api.Tests.Hosting;

/// <summary>
/// Regression tests from the security pass (plan section 9, chunk G7). They walk the routes the app really maps, so a
/// route added later that forgets the session check or the anti-forgery check fails here.
/// </summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed partial class SecurityReviewTests(SqlServerFixture sql)
{
    // The only API routes a caller without a session may use (method and route template).
    private static readonly HashSet<string> _public =
    [
        "GET /api/health",
        "GET /api/health/ready",
        "GET /api/auth/me",
        "GET /api/auth/github/login",
        "POST /api/auth/logout",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Dictionary<string, string?> Settings(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => (string?)p.Value);

    [GeneratedRegex(@"\{(?<name>\w+)(?::(?<kind>\w+))?\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex Parameter();

    /// <summary>Every API route and method the app maps, with route values filled in.</summary>
    private static List<(string Method, string Template, string Url)> ApiRoutes(IServiceProvider services)
    {
        var routes = new List<(string, string, string)>();
        foreach (var endpoint in services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var template = "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
            if (!template.StartsWith("/api/", StringComparison.Ordinal))
            {
                continue;
            }

            var url = Parameter().Replace(template, m => m.Groups["kind"].Value == "guid" ? Guid.NewGuid().ToString() : "ABC234");
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            foreach (var method in methods)
            {
                routes.Add((method, template.TrimEnd('/'), url));
            }
        }

        return routes;
    }

    private static HttpRequestMessage Build(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method is "POST" or "PUT" or "PATCH")
        {
            request.Content = JsonContent.Create(new { }, options: ApiHarness.Json);
        }

        return request;
    }

    private static bool IsUnsafe(string method) => method is "POST" or "PUT" or "PATCH" or "DELETE";

    // --- Item 2 and 10: authorisation ----------------------------------------------------------

    [Fact]
    public async Task Every_api_route_except_the_public_ones_refuses_a_caller_without_a_session()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var anonymous = api.CreateSignedOutClient();
        var routes = ApiRoutes(api.Services);
        Assert.True(routes.Count >= 32, $"expected the whole API to be enumerated, found {routes.Count} routes");

        var open = new List<string>();
        foreach (var (method, template, url) in routes)
        {
            if (_public.Contains($"{method} {template}"))
            {
                continue;
            }

            using var response = await anonymous.SendAsync(Build(method, url), Token);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                open.Add($"{method} {template} answered {(int)response.StatusCode}");
            }
        }

        Assert.True(open.Count == 0, string.Join("; ", open));
    }

    [Fact]
    public async Task The_public_routes_listed_here_are_real_routes()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        var mapped = ApiRoutes(api.Services).Select(r => $"{r.Method} {r.Template}").ToHashSet();

        Assert.All(_public, p => Assert.Contains(p, mapped));
    }

    // --- Item 4: anti-forgery on every unsafe method -------------------------------------------

    [Fact]
    public async Task Every_unsafe_api_route_refuses_a_request_without_the_anti_forgery_header()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var member = api.CreateUser("Ada");
        (await member.GetAsync("/api/auth/me", Token)).EnsureSuccessStatusCode();
        var room = await ApiHarness.NewRoomAsync(member, new { name = "Forms" }, Token);

        // A signed-in person's cookies, but a request another site started: no X-XSRF-TOKEN header.
        using var browser = api.CreateClient(handleCookies: false);
        browser.DefaultRequestHeaders.Add("Cookie", member.CookieHeader);
        var accepted = new List<string>();
        foreach (var (method, template, url) in ApiRoutes(api.Services).Where(r => IsUnsafe(r.Method)))
        {
            using var response = await browser.SendAsync(Build(method, url.Replace("ABC234", room.Code, StringComparison.Ordinal)), Token);
            if (response.StatusCode != HttpStatusCode.BadRequest)
            {
                accepted.Add($"{method} {template} answered {(int)response.StatusCode}");
            }
        }

        Assert.Empty(accepted);
    }

    // --- Item 4: the real-time connection checks where the browser came from -------------------

    private static async Task<HttpStatusCode> NegotiateAsync(HttpClient client, string code, string? origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/hubs/room/negotiate?negotiateVersion=1&room={code}");
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        using var response = await client.SendAsync(request, Token);
        return response.StatusCode;
    }

    [Fact]
    public async Task The_hub_refuses_a_page_from_another_origin_even_with_a_valid_session()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var member = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(member, new { name = "Origins" }, Token);

        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(member, room.Code, null));
        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(member, room.Code, "http://localhost"));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(member, room.Code, "https://evil.example"));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(member, room.Code, "http://localhost:4200"));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(member, room.Code, "null"));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(member, room.Code, "http://localhost.evil.example"));
    }

    [Fact]
    public async Task The_hub_accepts_an_origin_listed_in_the_settings_and_nothing_else()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:AllowedOrigins:0", "https://staging.example"),
            ("Security:AllowedOrigins:1", "http://localhost:4200/app")));
        using var member = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(member, new { name = "Origins" }, Token);

        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(member, room.Code, "https://staging.example"));
        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(member, room.Code, "HTTPS://Staging.Example"));
        // A listed entry with a path is not an origin, so it never matches.
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(member, room.Code, "http://localhost:4200"));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(member, room.Code, "https://evil.example"));
    }

    // --- Item 11: abuse limits -----------------------------------------------------------------

    [Fact]
    public async Task The_sign_in_endpoints_have_their_own_small_budget()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RateLimits:SignInRequestsPerMinute", "3")));
        using var client = api.CreateClient();

        for (var i = 0; i < 3; i++)
        {
            using var ok = await client.GetAsync("/api/auth/github/login", Token);
            Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        }

        using var limited = await client.GetAsync("/api/auth/github/login", Token);
        using var callback = await client.GetAsync("/api/auth/github/callback?code=x&state=y", Token);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta?.TotalSeconds > 0);
        Assert.Equal(HttpStatusCode.TooManyRequests, callback.StatusCode);

        // The rest of the API keeps its own, larger budget.
        using var me = await client.GetAsync("/api/auth/me", Token);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    // --- Item 16: security events are logged, without secrets ----------------------------------

    [Fact]
    public async Task Sign_ins_refusals_facilitator_changes_and_rate_limits_are_logged_with_a_login_and_nothing_secret()
    {
        var capture = new CapturingLoggerProvider();
        await using var api = await ApiHarness.StartAsync(
            sql,
            settings: Settings(("Security:RateLimits:SignInRequestsPerMinute", "50"), ("Security:RateLimits:GitHubFetchesPerUserPerMinute", "1")),
            configure: b => b.ConfigureServices(s => s.AddLogging(l => l.AddProvider(capture).SetMinimumLevel(LogLevel.Trace))));

        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, new { name = "Audit" }, Token);
        using var grace = api.CreateUser("Grace");
        (await ApiHarness.JoinAsync(grace, room.Code, new { }, Token)).EnsureSuccessStatusCode();
        using var takeOver = await grace.PostAsJsonAsync($"/api/rooms/{room.Code}/facilitator", new { }, ApiHarness.Json, Token);
        takeOver.EnsureSuccessStatusCode();

        api.GitHub!.EnsureUser("mallory", "Mallory");
        api.GitHub.RemoveFromOrganization("mallory");
        using var refused = await api.SignInAsync("mallory", cancellationToken: Token);
        Assert.StartsWith("/access-denied?reason=not-member", refused.Location!.OriginalString, StringComparison.Ordinal);

        await using var db = api.CreateDbContext();
        var roomId = (await db.Rooms.SingleAsync(r => r.Code == room.Code, Token)).Id;
        var text = capture.Text();
        Assert.Contains("Signed in ada", text, StringComparison.Ordinal);
        Assert.Contains("Sign-in refused for mallory: not-member", text, StringComparison.Ordinal);
        Assert.Contains($"Facilitator of room {roomId} changed (TookOver)", text, StringComparison.Ordinal);
        foreach (var secret in api.GitHub.AllUserTokensEverIssued.Concat([FakeGitHub.ClientSecret, ada.CsrfToken ?? "x-none"]))
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_rejected_request_is_logged_by_route_and_not_by_address()
    {
        var capture = new CapturingLoggerProvider();
        await using var api = await ApiHarness.StartAsync(
            sql,
            settings: Settings(("Security:RateLimits:SignInRequestsPerMinute", "1")),
            configure: b => b.ConfigureServices(s => s.AddLogging(l => l.AddProvider(capture).SetMinimumLevel(LogLevel.Trace))));
        using var client = api.CreateClient();
        using var first = await client.GetAsync("/api/auth/github/login", Token);
        using var second = await client.GetAsync("/api/auth/github/login", Token);

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        var line = Assert.Single(
            capture.Text().Split('\n'),
            l => l.Contains("Rate limit reached on", StringComparison.Ordinal));
        Assert.Equal("Rate limit reached on /api/auth/github/login; answered 429", line);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();

        public string Text() => string.Join('\n', _lines);

        public ILogger CreateLogger(string categoryName) => new Capture(this);

        public void Dispose()
        {
        }

        private sealed class Capture(CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var text = new StringBuilder(formatter(state, exception));
                if (exception is not null)
                {
                    text.Append(' ').Append(exception);
                }

                owner._lines.Enqueue(text.ToString());
            }
        }
    }
}
