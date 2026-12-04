using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Api.Tests.Rooms;

namespace PlanningPoker.Api.Tests.Hosting;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class HardeningApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Dictionary<string, string?> Settings(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => (string?)p.Value);

    // --- Rate limiting -------------------------------------------------------------------------

    [Fact]
    public async Task Wrong_passphrases_are_throttled_per_client_and_a_right_one_is_refused_during_the_lockout()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RateLimits:PassphraseFailuresPerClient", "3")));
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(
            client, new { name = "Locked", passphrase = "correct horse" }, Token);
        var other = await ApiHarness.NewRoomAsync(
            client, new { name = "Other", passphrase = "another one" }, Token);

        for (var i = 0; i < 3; i++)
        {
            using var guesser = api.CreateUser($"Guess{i}");
            using var wrong = await ApiHarness.JoinAsync(
                guesser, room.Code, new { passphrase = "nope" }, Token);
            Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        }

        using var late = api.CreateUser("Late");
        using var limited = await ApiHarness.JoinAsync(
            late, room.Code, new { passphrase = "correct horse" }, Token);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta?.TotalSeconds > 0);
        Assert.Contains("Too many passphrase attempts", await limited.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);

        using var grace = api.CreateUser("Grace");
        using var elsewhere = await ApiHarness.JoinAsync(
            grace, other.Code, new { passphrase = "another one" }, Token);
        Assert.Equal(HttpStatusCode.Created, elsewhere.StatusCode);
    }

    [Fact]
    public async Task A_correct_passphrase_resets_the_clients_count()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RateLimits:PassphraseFailuresPerClient", "3")));
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(
            client, new { name = "Locked", passphrase = "correct horse" }, Token);

        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < 2; i++)
            {
                using var guesser = api.CreateUser($"G{round}{i}");
                using var wrong = await ApiHarness.JoinAsync(
                    guesser, room.Code, new { passphrase = "nope" }, Token);
                Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
            }

            using var member = api.CreateUser($"Member{round}");
            using var right = await ApiHarness.JoinAsync(
                member, room.Code, new { passphrase = "correct horse" }, Token);
            Assert.Equal(HttpStatusCode.Created, right.StatusCode);
        }
    }

    [Fact]
    public async Task Creating_rooms_is_limited_per_client()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RateLimits:CreateRoomsPerMinute", "2")));
        using var client = api.CreateUser("Ada");

        using var first = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);
        using var second = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);
        using var third = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
        Assert.Equal("application/problem+json", third.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task All_api_calls_are_limited_per_client_but_health_is_not()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RateLimits:RequestsPerMinute", "3")));
        using var client = api.CreateClient();

        for (var i = 0; i < 10; i++)
        {
            using var health = await client.GetAsync("/api/health", Token);
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }

        for (var i = 0; i < 3; i++)
        {
            // Signed out, so the endpoint answers 401: the request got past the limiter.
            using var allowed = await client.GetAsync("/api/rooms/ZZZZZZ", Token);
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        using var over = await client.GetAsync("/api/rooms/ZZZZZZ", Token);
        Assert.Equal(HttpStatusCode.TooManyRequests, over.StatusCode);
        Assert.NotNull(over.Headers.RetryAfter);
    }

    [Fact]
    public async Task Rate_limits_can_be_switched_off()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RateLimits:Enabled", "false"),
            ("Security:RateLimits:CreateRoomsPerMinute", "1")));
        using var client = api.CreateUser("Ada");

        for (var i = 0; i < 4; i++)
        {
            using var response = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
    }

    // --- Forwarded headers and HTTPS -----------------------------------------------------------

    [Fact]
    public async Task Forwarded_for_gives_each_real_client_its_own_limit_when_the_proxy_is_trusted()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:ForwardedHeaders:Enabled", "true"),
            ("Security:ForwardedHeaders:AllowAnyProxy", "true"),
            ("Security:RateLimits:CreateRoomsPerMinute", "1")));
        using var client = api.CreateUser("Ada");

        using var a1 = await CreateRoomFromAsync(client, "203.0.113.10");
        using var a2 = await CreateRoomFromAsync(client, "203.0.113.10");
        using var b1 = await CreateRoomFromAsync(client, "203.0.113.11");
        Assert.Equal(HttpStatusCode.Created, a1.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, a2.StatusCode);
        Assert.Equal(HttpStatusCode.Created, b1.StatusCode);
    }

    [Fact]
    public async Task Forwarded_headers_are_ignored_unless_switched_on()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RateLimits:CreateRoomsPerMinute", "1")));
        using var client = api.CreateUser("Ada");

        using var first = await CreateRoomFromAsync(client, "203.0.113.10");
        using var second = await CreateRoomFromAsync(client, "203.0.113.11");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    [Fact]
    public async Task Forwarded_proto_makes_the_cookie_secure_behind_a_trusting_proxy_and_not_otherwise()
    {
        await using var trusting = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:ForwardedHeaders:Enabled", "true"),
            ("Security:ForwardedHeaders:AllowAnyProxy", "true")));
        await using var plain = await ApiHarness.StartAsync(sql);

        // Over plain HTTP, only a trusted X-Forwarded-Proto: https makes the cookies Secure.
        using var behindProxy = trusting.CreateClient();
        behindProxy.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        using var proxied = await behindProxy.GetAsync("/api/auth/github/login", Token);
        using var direct = plain.CreateClient();
        direct.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        using var ignored = await direct.GetAsync("/api/auth/github/login", Token);

        Assert.All(proxied.Headers.GetValues("Set-Cookie"), c => Assert.Contains("secure", c, StringComparison.OrdinalIgnoreCase));
        Assert.All(
            ignored.Headers.GetValues("Set-Cookie"),
            c => Assert.DoesNotContain("secure", c.Replace("samesite", string.Empty, StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase));

        // The session cookie is HttpOnly and SameSite=Lax as well.
        using var secureClient = trusting.CreateClient(handleCookies: true, baseAddress: new Uri("https://localhost"));
        using var signedIn = await trusting.SignInAsync("ada", client: secureClient, cancellationToken: Token);
        var session = Assert.Single(signedIn.SetCookies, c => c.StartsWith("pp_session=", StringComparison.Ordinal));
        Assert.Contains("secure", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", session, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Require_https_redirects_http_but_not_health_and_marks_cookies_secure_with_hsts()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(
            ("Security:RequireHttps", "true"),
            ("Security:HttpsPort", "443"),
            ("AllowedHosts", "app.example.test")));

        using var http = api.CreateClient(baseAddress: new Uri("http://app.example.test"));
        using var redirected = await ApiHarness.CreateRoomAsync(http, cancellationToken: Token);
        Assert.Equal(HttpStatusCode.PermanentRedirect, redirected.StatusCode);
        Assert.Equal("https://app.example.test/api/rooms", redirected.Headers.Location?.ToString());
        using var live = await http.GetAsync("/api/health", Token);
        using var ready = await http.GetAsync("/api/health/ready", Token);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        using var https = api.CreateUser("Ada", new Uri("https://app.example.test"));
        using var created = await ApiHarness.CreateRoomAsync(https, cancellationToken: Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Contains("max-age=", created.Headers.GetValues("Strict-Transport-Security").Single(), StringComparison.OrdinalIgnoreCase);

        using var secureClient = api.CreateClient(handleCookies: true, baseAddress: new Uri("https://app.example.test"));
        using var signIn = await api.SignInAsync("grace", client: secureClient, cancellationToken: Token);
        Assert.All(signIn.SetCookies, cookie => Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Require_https_forces_a_secure_cookie_even_when_the_proxy_headers_are_missing()
    {
        await using var api = await ApiHarness.StartAsync(sql, settings: Settings(("Security:RequireHttps", "true")));
        using var https = api.CreateClient(handleCookies: true, baseAddress: new Uri("https://localhost"));
        using var signIn = await api.SignInAsync("ada", client: https, cancellationToken: Token);
        Assert.All(signIn.SetCookies, cookie => Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase));
    }

    // --- Health --------------------------------------------------------------------------------

    [Fact]
    public async Task Ready_needs_the_database_but_live_does_not_and_neither_leaks_details()
    {
        await using var up = await ApiHarness.StartAsync(sql);
        await using var down = await ApiHarness.StartAgainstMissingDatabaseAsync(sql);

        using var upClient = up.CreateClient();
        using var downClient = down.CreateClient();
        using var upReady = await upClient.GetAsync("/api/health/ready", Token);
        using var downLive = await downClient.GetAsync("/api/health", Token);
        using var downReady = await downClient.GetAsync("/api/health/ready", Token);

        Assert.Equal(HttpStatusCode.OK, upReady.StatusCode);
        Assert.Equal("ok", (await upReady.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, downLive.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, downReady.StatusCode);
        var body = await downReady.Content.ReadAsStringAsync(Token);
        Assert.Equal("""{"status":"unavailable"}""", body);
        Assert.Contains("no-store", downReady.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
    }

    // --- Headers and the single-page app -------------------------------------------------------

    [Fact]
    public async Task Responses_carry_security_headers_and_the_api_policy_is_the_strictest()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/api/health", Token);

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("camera=()", response.Headers.GetValues("Permissions-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_published_web_app_is_served_with_a_deep_link_fallback_and_never_for_api_paths()
    {
        var webRoot = Directory.CreateTempSubdirectory("pp-webroot-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), "<!doctype html><title>Planning Poker</title>", Token);
            await File.WriteAllTextAsync(Path.Combine(webRoot, "main-ABC123.js"), "console.log(1)", Token);
            await File.WriteAllTextAsync(Path.Combine(webRoot, "favicon.ico"), "x", Token);
            await using var api = await ApiHarness.StartAsync(sql, configure: b => b.UseWebRoot(webRoot));
            using var client = api.CreateClient();

            using var root = await client.GetAsync("/", Token);
            using var deep = await client.GetAsync("/r/ABC234", Token);
            using var script = await client.GetAsync("/main-ABC123.js", Token);
            using var icon = await client.GetAsync("/favicon.ico", Token);
            using var missingFile = await client.GetAsync("/nope.js", Token);
            using var missingApi = await client.GetAsync("/api/nope", Token);

            Assert.Contains("Planning Poker", await root.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.OK, deep.StatusCode);
            Assert.Equal("text/html", deep.Content.Headers.ContentType?.MediaType);
            Assert.Contains("Planning Poker", await deep.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
            Assert.Equal("no-cache", deep.Headers.CacheControl?.ToString());
            Assert.Contains("script-src 'self'", deep.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
            Assert.Contains("script-src 'self';", deep.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
            Assert.Contains("immutable", script.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
            Assert.Equal("public, max-age=3600", icon.Headers.CacheControl?.ToString());
            Assert.Equal(HttpStatusCode.NotFound, missingFile.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, missingApi.StatusCode);
            Assert.DoesNotContain("<title>", await missingApi.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Trusted_types_are_required_of_the_page_only_when_switched_on(bool on)
    {
        var webRoot = Directory.CreateTempSubdirectory("pp-webroot-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), "<!doctype html><title>Planning Poker</title>", Token);
            await using var api = await ApiHarness.StartAsync(
                sql,
                settings: new Dictionary<string, string?> { ["Security:RequireTrustedTypes"] = on ? "true" : "false" },
                configure: b => b.UseWebRoot(webRoot));
            using var client = api.CreateClient();

            using var page = await client.GetAsync("/", Token);
            using var health = await client.GetAsync("/api/health", Token);

            var policy = page.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Equal(on, policy.Contains("require-trusted-types-for 'script'", StringComparison.Ordinal));
            Assert.StartsWith("default-src 'self'; script-src 'self';", policy, StringComparison.Ordinal);
            // The API never serves a page, so its policy stays the strictest either way.
            Assert.Equal("default-src 'none'; frame-ancestors 'none'", health.Headers.GetValues("Content-Security-Policy").Single());
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    // --- Logging -------------------------------------------------------------------------------

    [Fact]
    public async Task Logs_never_contain_a_session_a_github_token_or_a_passphrase()
    {
        var capture = new CapturingLoggerProvider();
        await using var api = await ApiHarness.StartAsync(
            sql,
            configure: b => b.ConfigureServices(s => s.AddLogging(l => l.AddProvider(capture).SetMinimumLevel(LogLevel.Trace))));
        const string passphrase = "correct horse battery staple";
        using var adaClient = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(adaClient, new { name = "Quiet", passphrase }, Token);
        using var graceClient = api.CreateUser("Grace");
        using var joinResponse = await ApiHarness.JoinAsync(graceClient, ada.Code, new { passphrase }, Token);
        var grace = await ApiHarness.ReadAsync<ParticipantSessionResponse>(joinResponse, Token);
        using var eveClient = api.CreateUser("Eve");
        using var wrong = await ApiHarness.JoinAsync(eveClient, ada.Code, new { passphrase = "guess" }, Token);
        (await ApiHarness.VoteAsync(graceClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();
        using var snapshot = await adaClient.GetAsync($"/api/rooms/{ada.Code}", Token);
        snapshot.EnsureSuccessStatusCode();

        var everything = capture.Text();
        Assert.Contains("answered 201", everything, StringComparison.Ordinal);
        Assert.Contains("/api/rooms/{code}/join", everything, StringComparison.Ordinal);
        var cookieValues = adaClient.CookieHeader.Split("; ").Concat(graceClient.CookieHeader.Split("; "))
            .Select(c => c[(c.IndexOf('=', StringComparison.Ordinal) + 1)..])
            .Where(v => v.Length > 8);
        var secrets = cookieValues
            .Concat(api.GitHub!.AllUserTokensEverIssued)
            .Concat([adaClient.CsrfToken ?? "x-none", passphrase, "guess", FakeGitHub.ClientSecret]);
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
        }

        Assert.NotEqual(grace.ParticipantId, ada.ParticipantId);
    }

    private static async Task<HttpResponseMessage> CreateRoomFromAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/rooms")
        {
            Content = JsonContent.Create(new { name = "Sprint", displayName = "Ada" }, options: ApiHarness.Json),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await client.SendAsync(request, Token);
    }

    private static string SetCookie(HttpResponseMessage response) =>
        string.Join(';', response.Headers.GetValues("Set-Cookie"));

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
                if (state is IEnumerable<KeyValuePair<string, object?>> values)
                {
                    foreach (var (key, value) in values)
                    {
                        text.Append(' ').Append(key).Append('=').Append(value);
                    }
                }

                if (exception is not null)
                {
                    text.Append(' ').Append(exception);
                }

                owner._lines.Enqueue(text.ToString());
            }
        }
    }
}
