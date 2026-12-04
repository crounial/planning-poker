using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Api.Tests.Rooms;
using PlanningPoker.Domain.Users;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Tests.Auth;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class SignInApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    internal static async Task<List<User>> UsersAsync(GitHubHost host)
    {
        await using var scope = host.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlanningPokerDbContext>();
        return await db.Users.AsNoTracking().ToListAsync(Token);
    }

    internal static async Task<JsonElement> MeAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/me", Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    // --- Starting the sign-in ------------------------------------------------------------------

    [Fact]
    public async Task Starting_a_sign_in_redirects_to_GitHub_with_PKCE_state_and_a_lax_correlation_cookie()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var client = host.Api.CreateClient();

        using var response = await client.GetAsync("/api/auth/github/login?returnUrl=%2Fr%2FABC123", Token);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.Equal("fake-github.test", location.Host);
        Assert.Equal("/login/oauth/authorize", location.AbsolutePath);
        var query = GitHubHost.ParseQuery(location);
        Assert.Equal(FakeGitHub.ClientId, query["client_id"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(43, query["code_challenge"].Length);
        Assert.True(query["state"].Length > 20);
        Assert.Equal("http://localhost/api/auth/github/callback", query["redirect_uri"]);
        Assert.False(query.ContainsKey("client_secret"));
        var cookies = string.Join(';', response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("pp_oauth_correlation", cookies, StringComparison.Ordinal);
        Assert.Contains("samesite=lax", cookies, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookies, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Asking_for_a_different_account_makes_GitHub_show_its_account_picker()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var client = host.Api.CreateClient();

        using var plain = await client.GetAsync("/api/auth/github/login", Token);
        using var choose = await client.GetAsync("/api/auth/github/login?select=1", Token);

        Assert.False(GitHubHost.ParseQuery(plain.Headers.Location!).ContainsKey("prompt"));
        Assert.Equal("select_account", GitHubHost.ParseQuery(choose.Headers.Location!)["prompt"]);
    }

    [Fact]
    public async Task Behind_a_TLS_terminating_proxy_the_redirect_uri_is_https()
    {
        await using var host = await GitHubHost.StartAsync(sql, settings: new Dictionary<string, string?>
        {
            ["Security:ForwardedHeaders:Enabled"] = "true",
            ["Security:ForwardedHeaders:AllowAnyProxy"] = "true",
        });
        using var client = host.Api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/github/login");
        request.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(request, Token);

        Assert.Equal("https://localhost/api/auth/github/callback", GitHubHost.ParseQuery(response.Headers.Location!)["redirect_uri"]);
    }

    [Fact]
    public async Task Without_GitHub_settings_the_app_says_so_and_rooms_cannot_be_used()
    {
        await using var api = await ApiHarness.StartAsync(sql, fakeGitHub: false);
        using var client = api.CreateSignedOutClient();

        var me = await MeAsync(client);
        using var login = await client.GetAsync("/api/auth/github/login", Token);

        Assert.False(me.GetProperty("enabled").GetBoolean());
        Assert.False(me.GetProperty("signedIn").GetBoolean());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, login.StatusCode);
        using var create = await ApiHarness.CreateRoomAsync(client, new { name = "Needs sign-in" }, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
    }

    // --- A member signs in ---------------------------------------------------------------------

    [Fact]
    public async Task A_member_signs_in_is_recorded_by_numeric_id_and_gets_a_cookie_with_nothing_secret_in_it()
    {
        await using var host = await GitHubHost.StartAsync(sql);

        using var attempt = await host.SignInAsync("ada", "/r/ABC123", cancellationToken: Token);

        Assert.Equal(HttpStatusCode.Redirect, attempt.Callback.StatusCode);
        Assert.Equal("/r/ABC123", attempt.Location!.OriginalString);
        var session = Assert.Single(attempt.SetCookies, c => c.StartsWith("pp_session=", StringComparison.Ordinal));
        Assert.Contains("httponly", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", session, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", session, StringComparison.OrdinalIgnoreCase);

        var user = Assert.Single(await UsersAsync(host));
        Assert.Equal(1001, user.GitHubUserId);
        Assert.Equal("ada", user.Login);
        Assert.Equal("Ada Lovelace", user.Name);
        Assert.Equal("Ada Lovelace", user.DisplayName);
        Assert.Equal(OrgRole.Member, user.OrgRole);
        Assert.Equal(MembershipState.Active, user.MembershipState);
        Assert.StartsWith("https://avatars.githubusercontent.com/", user.AvatarUrl, StringComparison.Ordinal);

        var me = await MeAsync(attempt.Client);
        Assert.True(me.GetProperty("signedIn").GetBoolean());
        Assert.Equal(FakeGitHub.Organization, me.GetProperty("organization").GetString());
        Assert.Equal("ada", me.GetProperty("account").GetProperty("login").GetString());
        Assert.Equal(user.Id, me.GetProperty("account").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task An_org_admin_is_recorded_as_admin_and_a_user_without_a_name_shows_their_login()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        host.GitHub["linus"].Membership = FakeMembership.Admin;

        using var attempt = await host.SignInAsync("linus", cancellationToken: Token);

        Assert.Equal(HttpStatusCode.Redirect, attempt.Callback.StatusCode);
        var user = Assert.Single(await UsersAsync(host));
        Assert.Equal(OrgRole.Admin, user.OrgRole);
        Assert.Null(user.Name);
        Assert.Equal("linus", user.DisplayName);
    }

    [Fact]
    public async Task An_unexpectedly_long_profile_name_is_cut_to_fit_rather_than_failing_the_sign_in()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        host.GitHub["ada"].Name = new string('x', 400);

        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);

        Assert.Equal(HttpStatusCode.Redirect, attempt.Callback.StatusCode);
        Assert.Equal(255, Assert.Single(await UsersAsync(host)).Name!.Length);
    }

    [Fact]
    public async Task Signing_in_again_updates_the_profile_and_a_renamed_account_is_still_the_same_user()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var first = await host.SignInAsync("ada", cancellationToken: Token);
        var before = Assert.Single(await UsersAsync(host));

        host.GitHub.Add(new FakeUser(1001, "ada-l", "Ada King"));
        using var second = await host.SignInAsync("ada-l", cancellationToken: Token);

        var after = Assert.Single(await UsersAsync(host));
        Assert.Equal(before.Id, after.Id);
        Assert.Equal("ada-l", after.Login);
        Assert.Equal("Ada King", after.Name);
        Assert.True(after.LastLoginAt >= before.LastLoginAt);
    }

    [Fact]
    public async Task The_users_GitHub_token_is_never_stored_and_is_revoked_at_GitHub()
    {
        await using var host = await GitHubHost.StartAsync(sql);

        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);

        var token = Assert.Single(host.GitHub.AllUserTokensEverIssued);
        Assert.Equal(token, Assert.Single(host.GitHub.RevokedTokens));
        Assert.DoesNotContain(attempt.SetCookies, c => c.Contains(token, StringComparison.Ordinal));
        Assert.DoesNotContain(attempt.SetCookies, c => c.Contains("ghu_", StringComparison.Ordinal));
        var user = Assert.Single(await UsersAsync(host));
        Assert.DoesNotContain(token, JsonSerializer.Serialize(user, ApiHarness.Json), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sign_in_code_cannot_be_replayed()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var first = await host.SignInAsync("ada", cancellationToken: Token);
        using var replayClient = host.Api.CreateClient(handleCookies: true);
        using var start = await replayClient.GetAsync("/api/auth/github/login", Token);
        var state = GitHubHost.ParseQuery(start.Headers.Location!)["state"];

        using var replay = await replayClient.GetAsync(
            $"/api/auth/github/callback?code={Uri.EscapeDataString(first.Code)}&state={Uri.EscapeDataString(state)}", Token);

        Assert.StartsWith("/access-denied?reason=unavailable", replay.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.DoesNotContain(replay.Headers.GetValues("Set-Cookie"), c => c.StartsWith("pp_session=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_callback_without_the_matching_correlation_cookie_is_refused()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var starter = host.Api.CreateClient(handleCookies: true);
        using var start = await starter.GetAsync("/api/auth/github/login", Token);
        var query = GitHubHost.ParseQuery(start.Headers.Location!);
        var code = host.GitHub.IssueCode("ada", query["code_challenge"]);

        // A different browser (no correlation cookie) presents a valid code and state: classic login CSRF.
        using var attacker = host.Api.CreateClient(handleCookies: true);
        using var response = await attacker.GetAsync(
            $"/api/auth/github/callback?code={code}&state={Uri.EscapeDataString(query["state"])}", Token);

        Assert.StartsWith("/access-denied?reason=unavailable", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Empty(await UsersAsync(host));
        Assert.False((await MeAsync(attacker)).GetProperty("signedIn").GetBoolean());
    }

    [Theory]
    [InlineData("https://evil.example/phish", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/api/rooms", "/")]
    [InlineData("/r/ABC123", "/r/ABC123")]
    public async Task The_return_address_cannot_send_the_browser_off_site(string returnUrl, string expected)
    {
        await using var host = await GitHubHost.StartAsync(sql);

        using var attempt = await host.SignInAsync("ada", returnUrl, cancellationToken: Token);

        Assert.Equal(expected, attempt.Location!.OriginalString);
    }

    // --- Refusals ------------------------------------------------------------------------------

    [Theory]
    [InlineData("Pending", "pending")]
    [InlineData("BillingManager", "billing-manager")]
    [InlineData("NotAffiliated", "not-member")]
    [InlineData("Blocked", "blocked")]
    [InlineData("ServerError", "unavailable")]
    [InlineData("RateLimited", "unavailable")]
    [InlineData("WrongOrganization", "unavailable")]
    public async Task Anyone_who_is_not_an_active_member_gets_no_session_and_is_sent_to_the_403_page(string membership, string reason)
    {
        await using var host = await GitHubHost.StartAsync(sql);
        host.GitHub["grace"].Membership = Enum.Parse<FakeMembership>(membership);

        using var attempt = await host.SignInAsync("grace", cancellationToken: Token);

        Assert.Equal(HttpStatusCode.Redirect, attempt.Callback.StatusCode);
        var destination = attempt.Location!.OriginalString;
        Assert.StartsWith($"/access-denied?reason={reason}", destination, StringComparison.Ordinal);
        Assert.DoesNotContain(attempt.SetCookies, c => c.StartsWith("pp_session=", StringComparison.Ordinal));
        Assert.Empty(await UsersAsync(host));
        Assert.False((await MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
        // Even a refusal does not leave the token behind.
        Assert.Single(host.GitHub.RevokedTokens);
    }

    [Fact]
    public async Task The_refusal_names_the_account_that_was_refused_so_the_page_can_say_who_it_was()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        host.GitHub["grace"].Membership = FakeMembership.NotAffiliated;

        using var attempt = await host.SignInAsync("grace", cancellationToken: Token);

        Assert.Equal("/access-denied?reason=not-member&login=grace", attempt.Location!.OriginalString);
    }

    [Fact]
    public async Task Cancelling_at_GitHub_ends_at_the_403_page_without_a_session()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var client = host.Api.CreateClient(handleCookies: true);
        using var start = await client.GetAsync("/api/auth/github/login", Token);
        var state = GitHubHost.ParseQuery(start.Headers.Location!)["state"];

        using var callback = await client.GetAsync($"/api/auth/github/callback?error=access_denied&state={Uri.EscapeDataString(state)}", Token);

        Assert.Equal("/access-denied?reason=cancelled", callback.Headers.Location!.OriginalString);
        Assert.False((await MeAsync(client)).GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task When_GitHub_is_down_nobody_is_let_in()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        host.GitHub.TokenEndpointDown = true;

        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);

        Assert.StartsWith("/access-denied?reason=unavailable", attempt.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Empty(await UsersAsync(host));
    }

    [Fact]
    public async Task A_known_user_who_is_no_longer_in_the_organization_is_marked_revoked_at_sign_in()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var member = await host.SignInAsync("ada", cancellationToken: Token);
        host.GitHub.RemoveFromOrganization("ada");

        using var again = await host.SignInAsync("ada", cancellationToken: Token);

        Assert.StartsWith("/access-denied?reason=not-member", again.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal(MembershipState.Revoked, Assert.Single(await UsersAsync(host)).MembershipState);
        // The earlier cookie is refused from now on.
        using var response = await member.Client.GetAsync("/api/auth/me", Token);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task The_access_denied_route_answers_403_and_is_never_cached()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var client = host.Api.CreateClient();

        using var response = await client.GetAsync("/access-denied?reason=not-member&login=grace", Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    // --- Cookie lifetime, logout, CSRF ---------------------------------------------------------

    [Fact]
    public async Task The_session_ends_at_an_absolute_time_even_while_in_use()
    {
        await using var host = await GitHubHost.StartAsync(sql, settings: new Dictionary<string, string?>
        {
            ["GitHub:SessionLifetime"] = "00:00:04",
        });
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        Assert.True((await MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());

        // Activity must not extend it.
        await Task.Delay(TimeSpan.FromSeconds(1.5), Token);
        Assert.True((await MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
        await Task.Delay(TimeSpan.FromSeconds(3), Token);

        Assert.False((await MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task Signing_out_needs_the_CSRF_header_and_then_ends_the_session()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        using var me = await attempt.Client.GetAsync("/api/auth/me", Token);
        var xsrf = me.Headers.GetValues("Set-Cookie")
            .Select(c => c.Split(';')[0])
            .Single(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal))["XSRF-TOKEN=".Length..];

        using var withoutHeader = await attempt.Client.PostAsync("/api/auth/logout", content: null, Token);
        Assert.Equal(HttpStatusCode.BadRequest, withoutHeader.StatusCode);
        Assert.True((await MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
        using var withHeader = await attempt.Client.SendAsync(request, Token);

        Assert.Equal(HttpStatusCode.NoContent, withHeader.StatusCode);
        Assert.False((await MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task A_cross_site_form_post_cannot_sign_the_member_out()
    {
        await using var host = await GitHubHost.StartAsync(sql);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        using var form = new FormUrlEncodedContent([new KeyValuePair<string, string>("x", "y")]);

        using var response = await attempt.Client.PostAsync("/api/auth/logout", form, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
    }

    // --- Logging -------------------------------------------------------------------------------

    [Fact]
    public async Task Nothing_secret_reaches_the_logs_during_a_sign_in()
    {
        var logs = new CapturingLoggerProvider();
        await using var host = await GitHubHost.StartAsync(
            sql, services: collection => collection.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)));

        using var ok = await host.SignInAsync("ada", cancellationToken: Token);
        host.GitHub["grace"].Membership = FakeMembership.NotAffiliated;
        using var refused = await host.SignInAsync("grace", cancellationToken: Token);

        var text = logs.Text;
        Assert.NotEmpty(text);
        foreach (var secret in new[] { ok.Code, ok.State, refused.Code, refused.State, FakeGitHub.ClientSecret, "ghu_fake", "ghs_fake", "-----BEGIN" }
                     .Concat(host.GitHub.AllUserTokensEverIssued))
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }

    // --- Production guards ---------------------------------------------------------------------

    [Theory]
    [InlineData("GitHub:Organization", "")]
    [InlineData("GitHub:ClientSecret", "@Microsoft.KeyVault(SecretUri=https://vault.example/secrets/x)")]
    [InlineData("GitHub:PrivateKey", "")]
    [InlineData("GitHub:TokenEndpoint", "http://localhost:5090/login/oauth/access_token")]
    public async Task Production_refuses_to_start_with_a_missing_or_unresolved_GitHub_setting(string key, string value)
    {
        await using var api = await ApiHarness.StartAsync(sql, environment: "Production", settings: new Dictionary<string, string?> { [key] = value });

        var failure = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var client = api.CreateClient();
            using var response = await client.GetAsync("/api/health", Token);
        });

        Assert.Contains(key, failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_organization_comes_only_from_configuration()
    {
        await using var host = await GitHubHost.StartAsync(sql, settings: new Dictionary<string, string?>
        {
            ["GitHub:Organization"] = "another-org",
        });
        host.GitHub.Add(new FakeUser(2001, "zed"));

        using var attempt = await host.SignInAsync("zed", cancellationToken: Token);

        // The fake echoes the organization it was asked about, so the member is allowed for "another-org" too:
        // what matters is that the name asked about is the configured one.
        Assert.Contains(host.GitHub.Requests, r => r.Path == "/user/memberships/orgs/another-org");
        Assert.Equal("another-org", (await MeAsync(attempt.Client)).GetProperty("organization").GetString());
    }
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();

    public string Text => string.Join('\n', _lines);

    public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Capture(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            owner._lines.Enqueue($"{category}: {formatter(state, exception)} {exception}");
        }
    }
}
