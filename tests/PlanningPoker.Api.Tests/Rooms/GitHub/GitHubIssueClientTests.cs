using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Auth;
using PlanningPoker.Api.Tests.Auth;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms.GitHub;

/// <summary>The issue call of the GitHub client: what it asks for, what it accepts, and where it refuses to go.</summary>
public sealed class GitHubIssueClientTests
{
    private const string Token = "ghs_fake_installation_token";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static readonly Uri _api = new("https://api.github.example/");
    private static readonly DateTimeOffset _now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _clock = new(_now);
    private readonly RecordingLogger _logger = new();
    private readonly List<(Uri Uri, string? Accept, string? Version, string? Agent, string? IfNoneMatch, string? Authorization)> _seen = [];

    private static string IssueJson(
        long id = 501,
        int number = 12,
        string state = "open",
        string repo = "app",
        string owner = "fake-org",
        string? htmlUrl = null,
        bool pullRequest = false,
        string bodyHtml = "<p>Body</p>") =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = id,
            ["number"] = number,
            ["title"] = "Fix the login",
            ["state"] = state,
            ["html_url"] = htmlUrl ?? $"https://github.com/{owner}/{repo}/{(pullRequest ? "pull" : "issues")}/{number}",
            ["updated_at"] = "2026-12-01T10:00:00Z",
            ["body_html"] = bodyHtml,
            ["pull_request"] = pullRequest ? new { url = "https://api.github.com/x" } : null,
        });

    private GitHubApiClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new Stub(request =>
        {
            _seen.Add((
                request.RequestUri!,
                string.Join(",", request.Headers.Accept),
                request.Headers.TryGetValues("X-GitHub-Api-Version", out var v) ? v.Single() : null,
                request.Headers.UserAgent.ToString(),
                request.Headers.TryGetValues("If-None-Match", out var m) ? m.Single() : null,
                request.Headers.Authorization?.ToString()));
            return respond(request);
        });
        var options = new GitHubOptions { Organization = "fake-org", ApiBaseUrl = _api };
        return new GitHubApiClient(new Factory(handler), Options.Create(options), _logger, _clock);
    }

    private static HttpResponseMessage Json(string json, string? etag = "W/\"abc\"")
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (etag is not null)
        {
            response.Headers.TryAddWithoutValidation("ETag", etag);
        }

        return response;
    }

    private static HttpResponseMessage Status(int status, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status);
        foreach (var (name, value) in headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    [Fact]
    public async Task It_asks_for_html_json_with_the_pinned_api_version_and_a_user_agent()
    {
        var client = Client(_ => Json(IssueJson()));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.Equal(GitHubOutcome.Ok, result.Outcome);
        var request = Assert.Single(_seen);
        Assert.Equal("https://api.github.example/repos/fake-org/app/issues/12", request.Uri.AbsoluteUri);
        Assert.Equal("application/vnd.github.html+json", request.Accept);
        Assert.Equal("2026-03-10", request.Version);
        Assert.Equal("planning-poker/1", request.Agent);
        Assert.Equal($"Bearer {Token}", request.Authorization);
        Assert.Null(request.IfNoneMatch);
    }

    [Fact]
    public async Task It_reads_the_issue_fields_and_the_etag()
    {
        var client = Client(_ => Json(IssueJson(id: 7001, number: 12, state: "closed", pullRequest: true, bodyHtml: "<p>Hi</p>"), "W/\"v1\""));

        var issue = (await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation)).Issue!;

        Assert.Equal(7001, issue.Id);
        Assert.Equal("fake-org", issue.Owner);
        Assert.Equal("app", issue.Repo);
        Assert.Equal(12, issue.Number);
        Assert.Equal("Fix the login", issue.Title);
        Assert.Equal(IssueState.Closed, issue.State);
        Assert.Equal(IssueKind.PullRequest, issue.Kind);
        Assert.Equal("<p>Hi</p>", issue.BodyHtml);
        Assert.Equal("W/\"v1\"", issue.ETag);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), issue.UpdatedAt);
        Assert.Equal("https://github.com/fake-org/app/pull/12", issue.HtmlUrl);
    }

    [Fact]
    public async Task An_issue_without_a_body_has_an_empty_one()
    {
        var json = JsonSerializer.Serialize(new { id = 1, number = 3, title = "t", state = "open", html_url = "https://github.com/fake-org/app/issues/3", body_html = (string?)null });
        var client = Client(_ => Json(json));

        var issue = (await client.GetIssueAsync(Token, "fake-org", "app", 3, null, Cancellation)).Issue!;

        Assert.Equal(string.Empty, issue.BodyHtml);
        Assert.Equal(IssueKind.Issue, issue.Kind);
        Assert.Null(issue.UpdatedAt);
    }

    [Fact]
    public async Task A_stored_etag_makes_the_request_conditional_and_304_means_not_modified()
    {
        var client = Client(_ => Status(304, ("ETag", "W/\"abc\"")));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, "W/\"abc\"", Cancellation);

        Assert.Equal(GitHubOutcome.NotModified, result.Outcome);
        Assert.Null(result.Issue);
        Assert.Equal("W/\"abc\"", Assert.Single(_seen).IfNoneMatch);
    }

    [Theory]
    [InlineData(404, "NotFound")]
    [InlineData(410, "Gone")]
    [InlineData(401, "Unauthorized")]
    [InlineData(403, "Forbidden")]
    [InlineData(500, "Unavailable")]
    [InlineData(502, "Unavailable")]
    [InlineData(503, "Unavailable")]
    public async Task Failures_are_told_apart(int status, string expected)
    {
        var client = Client(_ => Status(status));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.Equal(expected, result.Outcome.ToString());
        Assert.Null(result.Issue);
    }

    [Fact]
    public async Task A_rate_limit_says_when_to_try_again_from_x_ratelimit_reset()
    {
        var reset = _now.AddMinutes(7).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var client = Client(_ => Status(403, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", reset)));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.Equal(GitHubOutcome.RateLimited, result.Outcome);
        Assert.Equal(_now.AddMinutes(7), result.RetryAt);
    }

    [Fact]
    public async Task A_secondary_rate_limit_with_retry_after_wins_over_the_reset_header()
    {
        var client = Client(_ => Status(429, ("retry-after", "120"), ("x-ratelimit-reset", "1")));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.Equal(GitHubOutcome.RateLimited, result.Outcome);
        Assert.Equal(_now.AddSeconds(120), result.RetryAt);
    }

    [Fact]
    public async Task A_moved_issue_is_followed_once_on_the_same_host_without_the_old_etag()
    {
        var client = Client(request => request.RequestUri!.AbsolutePath == "/repos/fake-org/old/issues/4"
            ? RedirectTo("https://api.github.example/repos/fake-org/new/issues/9")
            : Json(IssueJson(id: 777, number: 9, repo: "new")));

        var result = await client.GetIssueAsync(Token, "fake-org", "old", 4, "W/\"old\"", Cancellation);

        Assert.Equal(GitHubOutcome.Ok, result.Outcome);
        Assert.Equal("new", result.Issue!.Repo);
        Assert.Equal(9, result.Issue.Number);
        Assert.Equal(2, _seen.Count);
        Assert.Equal("W/\"old\"", _seen[0].IfNoneMatch);
        Assert.Null(_seen[1].IfNoneMatch);
        Assert.Equal($"Bearer {Token}", _seen[1].Authorization);
    }

    [Theory]
    [InlineData("https://evil.example/repos/fake-org/new/issues/9")]
    [InlineData("https://api.github.example:8443/repos/fake-org/new/issues/9")]
    [InlineData("http://api.github.example/repos/fake-org/new/issues/9")]
    [InlineData("https://api.github.example/user")]
    [InlineData("https://api.github.example/repos/fake-org/new/issues/9/comments")]
    [InlineData("https://api.github.example/repos/fake-org/new/../../../user")]
    public async Task A_redirect_anywhere_but_to_an_issue_on_the_api_host_is_never_followed(string location)
    {
        var client = Client(_ => RedirectTo(location));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.Equal(GitHubOutcome.Unavailable, result.Outcome);
        Assert.Single(_seen);
    }

    [Fact]
    public async Task A_second_redirect_is_not_followed()
    {
        var client = Client(_ => RedirectTo("https://api.github.example/repos/fake-org/new/issues/9"));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.Equal(GitHubOutcome.Unavailable, result.Outcome);
        Assert.Equal(2, _seen.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"id\":1,\"number\":3,\"title\":\"t\",\"state\":\"open\"}")]
    [InlineData("{\"id\":1,\"number\":3,\"title\":\"t\",\"state\":\"open\",\"html_url\":\"https://evil.example/fake-org/app/issues/3\"}")]
    [InlineData("{\"id\":1,\"number\":3,\"title\":\"t\",\"state\":\"open\",\"html_url\":\"https://github.com/fake-org/app/issues/4\"}")]
    [InlineData("{\"id\":1,\"number\":3,\"title\":\"t\",\"state\":\"open\",\"html_url\":\"https://github.com/fake-org/app/discussions/3\"}")]
    [InlineData("{\"id\":\"x\",\"number\":3,\"title\":\"t\",\"state\":\"open\",\"html_url\":\"https://github.com/fake-org/app/issues/3\"}")]
    public async Task An_answer_that_is_not_an_issue_is_unavailable(string body)
    {
        var client = Client(_ => Json(body));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 3, null, Cancellation);

        Assert.Equal(GitHubOutcome.Unavailable, result.Outcome);
    }

    [Fact]
    public async Task A_network_failure_is_unavailable()
    {
        var client = Client(_ => throw new HttpRequestException("connection refused"));

        var result = await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.Equal(GitHubOutcome.Unavailable, result.Outcome);
    }

    [Fact]
    public async Task Neither_the_token_nor_the_body_is_ever_logged()
    {
        var client = Client(_ => Json(IssueJson(bodyHtml: "<p>TOP-SECRET-BODY</p>")));
        await client.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);
        var failing = Client(_ => Status(500));
        await failing.GetIssueAsync(Token, "fake-org", "app", 12, null, Cancellation);

        Assert.NotEmpty(_logger.Messages);
        Assert.All(_logger.Messages, message =>
        {
            Assert.DoesNotContain(Token, message, StringComparison.Ordinal);
            Assert.DoesNotContain("TOP-SECRET-BODY", message, StringComparison.Ordinal);
        });
    }

    private static HttpResponseMessage RedirectTo(string location)
    {
        var response = Status(301);
        response.Headers.TryAddWithoutValidation("Location", location);
        return response;
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = _api };
    }

    private sealed class RecordingLogger : ILogger<GitHubApiClient>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (exception is not null)
            {
                Messages.Add(exception.ToString());
            }
        }
    }
}
