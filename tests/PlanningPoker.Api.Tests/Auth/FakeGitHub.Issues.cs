using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace PlanningPoker.Api.Tests.Auth;

/// <summary>How the fake answers a request for one issue.</summary>
internal enum FakeIssueMode
{
    Normal,
    NotFound,
    Gone,
    RateLimited,
    ServerError,
}

internal sealed class FakeIssue(long id, string owner, string repo, int number)
{
    public long Id { get; set; } = id;

    public string Owner { get; } = owner;

    public string Repo { get; } = repo;

    public int Number { get; } = number;

    public string Title { get; set; } = "An issue";

    public string State { get; set; } = "open";

    public bool IsPullRequest { get; set; }

    /// <summary>What GitHub renders for the body (the <c>body_html</c> field of the <c>html+json</c> media type).</summary>
    public string BodyHtml { get; set; } = string.Empty;

    public FakeIssueMode Mode { get; set; }

    /// <summary>When set, a request for this issue is answered with <c>301</c> to that issue (a transfer).</summary>
    public FakeIssue? MovedTo { get; set; }

    /// <summary>The ETag changes with every edit; it is what <c>If-None-Match</c> is compared with.</summary>
    public int Revision { get; set; } = 1;

    public string ETag => string.Create(CultureInfo.InvariantCulture, $"W/\"{Id:x}-{Revision}\"");

    /// <summary>Edits what GitHub would show: a new revision, so the old ETag no longer matches.</summary>
    public void Edit(string? title = null, string? bodyHtml = null, string? state = null)
    {
        Title = title ?? Title;
        BodyHtml = bodyHtml ?? BodyHtml;
        State = state ?? State;
        Revision++;
    }

    public string HtmlUrl => string.Create(
        CultureInfo.InvariantCulture,
        $"https://github.com/{Owner}/{Repo}/{(IsPullRequest ? "pull" : "issues")}/{Number}");
}

/// <summary>The headers the app sent for an issue request, for assertions.</summary>
internal sealed record FakeIssueRequest(
    string Path,
    string? Authorization,
    string? Accept,
    string? ApiVersion,
    string? UserAgent,
    string? IfNoneMatch);

internal sealed partial class FakeGitHub
{
    private readonly ConcurrentDictionary<string, FakeIssue> _issues = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<FakeIssueRequest> _issueRequests = new();
    private long _issueIds = 9_000;

    public IReadOnlyCollection<FakeIssueRequest> IssueRequests => [.. _issueRequests];

    /// <summary>Adds (or replaces) an issue of the fake organization, with a fresh GitHub id.</summary>
    public FakeIssue AddIssue(
        string repo,
        int number,
        string title,
        string bodyHtml = "",
        string state = "open",
        bool pullRequest = false,
        string? owner = null)
    {
        var issue = new FakeIssue(Interlocked.Increment(ref _issueIds), owner ?? Organization, repo, number)
        {
            Title = title,
            BodyHtml = bodyHtml,
            State = state,
            IsPullRequest = pullRequest,
        };
        _issues[$"{issue.Owner}/{issue.Repo}#{number}"] = issue;
        return issue;
    }

    private HttpResponseMessage IssueResponse(HttpRequestMessage request, string? bearer, string owner, string repo, string number)
    {
        _issueRequests.Enqueue(new FakeIssueRequest(
            request.RequestUri!.AbsolutePath,
            request.Headers.Authorization?.ToString(),
            string.Join(",", request.Headers.Accept.Select(a => a.ToString())),
            request.Headers.TryGetValues("X-GitHub-Api-Version", out var version) ? version.FirstOrDefault() : null,
            request.Headers.UserAgent.ToString(),
            request.Headers.TryGetValues("If-None-Match", out var match) ? match.FirstOrDefault() : null));

        if (bearer is null || !_installationTokens.TryGetValue(bearer, out var expires) || expires <= _clock.GetUtcNow())
        {
            return Status(401);
        }

        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || !_issues.TryGetValue($"{owner}/{repo}#{n}", out var issue))
        {
            return Status(404);
        }

        switch (issue.Mode)
        {
            case FakeIssueMode.NotFound:
                return Status(404);
            case FakeIssueMode.Gone:
                return Status(410);
            case FakeIssueMode.ServerError:
                return Status(503);
            case FakeIssueMode.RateLimited:
                return Status(
                    403,
                    ("x-ratelimit-remaining", "0"),
                    ("x-ratelimit-reset", _clock.GetUtcNow().AddMinutes(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
        }

        if (issue.MovedTo is { } moved)
        {
            var redirect = Status(301);
            redirect.Headers.Location = new Uri(Origin, $"repos/{moved.Owner}/{moved.Repo}/issues/{moved.Number}");
            return redirect;
        }

        var matchHeader = request.Headers.TryGetValues("If-None-Match", out var values) ? values.FirstOrDefault() : null;
        if (matchHeader == issue.ETag)
        {
            return Status(304, ("ETag", issue.ETag));
        }

        var wantsHtml = request.Headers.Accept.Any(a => a.MediaType?.Contains("html", StringComparison.Ordinal) == true);
        var payload = new Dictionary<string, object?>
        {
            ["id"] = issue.Id,
            ["number"] = issue.Number,
            ["title"] = issue.Title,
            ["state"] = issue.State,
            ["html_url"] = issue.HtmlUrl,
            ["repository_url"] = $"https://api.github.com/repos/{issue.Owner}/{issue.Repo}",
            ["updated_at"] = "2026-12-01T10:00:00Z",
        };
        if (issue.IsPullRequest)
        {
            payload["pull_request"] = new { url = $"https://api.github.com/repos/{issue.Owner}/{issue.Repo}/pulls/{issue.Number}" };
        }

        // GitHub's documented media types: raw (the default) returns body, html returns body_html instead, full both.
        if (wantsHtml)
        {
            payload["body_html"] = issue.BodyHtml;
        }
        else
        {
            payload["body"] = "raw markdown";
        }

        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        response.Headers.TryAddWithoutValidation("ETag", issue.ETag);
        return response;
    }
}
