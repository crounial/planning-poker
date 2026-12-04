using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Auth;

// An issue or pull request as GitHub returned it with the html+json media type. Id is GitHub's id of the issue
// (a pull request's issue id), stable across renames of the repository. HtmlUrl is GitHub's own html_url, checked
// to be https://github.com/owner/repo/(issues|pull)/n. BodyHtml is GitHub's rendering, not yet sanitized.
internal sealed record GitHubIssue(
    long Id,
    string Owner,
    string Repo,
    int Number,
    string Title,
    string HtmlUrl,
    IssueState State,
    IssueKind Kind,
    string BodyHtml,
    DateTimeOffset? UpdatedAt,
    string? ETag);

// The answer to an issue fetch. RetryAt is set for a rate limit.
internal sealed record GitHubIssueResult(
    GitHubOutcome Outcome,
    GitHubIssue? Issue = null,
    DateTimeOffset? RetryAt = null,
    int? Status = null);

internal sealed partial class GitHubApiClient
{
    private static readonly MediaTypeWithQualityHeaderValue _htmlJson = new("application/vnd.github.html+json");

    private TimeProvider Clock => clock ?? TimeProvider.System;

    [GeneratedRegex(@"^/(?:repos/[A-Za-z0-9._-]{1,100}/[A-Za-z0-9._-]{1,100}|repositories/[0-9]{1,19})/issues/[0-9]{1,10}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex IssueRedirectPattern();

    [GeneratedRegex(@"^https://github\.com/([A-Za-z0-9-]{1,39})/([A-Za-z0-9._-]{1,100})/(issues|pull)/([0-9]{1,10})$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex HtmlUrlPattern();

    /// <summary>
    /// <c>GET /repos/{owner}/{repo}/issues/{number}</c> with the installation token. The caller passes only parts the
    /// link parser validated; the address is built here and nothing else is ever requested. With <paramref name="etag"/>
    /// the request is conditional (<c>304</c> costs no rate limit). A <c>301</c> (the issue moved to another repository)
    /// is followed once, and only to an issue address on the same API host.
    /// </summary>
    public async Task<GitHubIssueResult> GetIssueAsync(
        string installationToken,
        string owner,
        string repo,
        int number,
        string? etag,
        CancellationToken cancellationToken)
    {
        var path = string.Create(
            CultureInfo.InvariantCulture,
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/issues/{number}");
        var first = await SendIssueAsync(path, installationToken, etag, cancellationToken);
        if (first.Outcome != GitHubOutcome.Redirected || first.Location is null)
        {
            return first.Result;
        }

        // Moved: follow once, to an issue address on our API host. A conditional header would mismatch another issue.
        var location = first.Location;
        var apiBase = options.Value.ApiBaseUrl;
        if (!location.IsAbsoluteUri)
        {
            location = new Uri(apiBase, location);
        }

        var prefix = apiBase.AbsolutePath.TrimEnd('/');
        var sameHost = string.Equals(location.Scheme, apiBase.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(location.Authority, apiBase.Authority, StringComparison.OrdinalIgnoreCase);
        var target = location.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)
            ? location.AbsolutePath[prefix.Length..]
            : string.Empty;
        if (!sameHost || !IssueRedirectPattern().IsMatch(target))
        {
            LogRedirectRefused(logger);
            return new GitHubIssueResult(GitHubOutcome.Unavailable, Status: first.Result.Status);
        }

        var second = await SendIssueAsync(target.TrimStart('/'), installationToken, null, cancellationToken);
        return second.Outcome == GitHubOutcome.Redirected ? new GitHubIssueResult(GitHubOutcome.Unavailable, Status: second.Result.Status) : second.Result;
    }

    private async Task<(GitHubOutcome Outcome, Uri? Location, GitHubIssueResult Result)> SendIssueAsync(
        string relativePath,
        string installationToken,
        string? etag,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, relativePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", installationToken);
        request.Headers.Accept.Add(_htmlJson);
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", options.Value.ApiVersion);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("planning-poker", "1"));
        if (!string.IsNullOrEmpty(etag))
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        }

        try
        {
            using var client = httpClients.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            var status = (int)response.StatusCode;
            var outcome = status switch
            {
                304 => GitHubOutcome.NotModified,
                410 => GitHubOutcome.Gone,
                _ => Classify(response),
            };

            if (outcome != GitHubOutcome.Ok)
            {
                LogCall(logger, "GET issue", status, outcome);
                DateTimeOffset? retryAt = outcome == GitHubOutcome.RateLimited ? RateLimitReset(response) : null;
                var location = status == 301 ? response.Headers.Location : null;
                return (outcome, location, new GitHubIssueResult(outcome, null, retryAt, status));
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(json);
            var issue = ReadIssue(document.RootElement, response.Headers.ETag?.ToString());
            return issue is null
                ? (GitHubOutcome.Unavailable, null, new GitHubIssueResult(GitHubOutcome.Unavailable, Status: status))
                : (GitHubOutcome.Ok, null, new GitHubIssueResult(GitHubOutcome.Ok, issue, Status: status));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException
            && !cancellationToken.IsCancellationRequested)
        {
            LogCallFailed(logger, "GET issue", exception.GetType().Name);
            return (GitHubOutcome.Unavailable, null, new GitHubIssueResult(GitHubOutcome.Unavailable));
        }
    }

    /// <summary>When a rate-limited call may be tried again: <c>retry-after</c> seconds, else <c>x-ratelimit-reset</c> (epoch seconds), else a minute.</summary>
    private DateTimeOffset RateLimitReset(HttpResponseMessage response)
    {
        var now = Clock.GetUtcNow();
        if (response.Headers.TryGetValues("retry-after", out var retry)
            && int.TryParse(retry.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return now.AddSeconds(Math.Clamp(seconds, 1, 3600));
        }

        if (response.Headers.TryGetValues("x-ratelimit-reset", out var reset)
            && long.TryParse(reset.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var epoch)
            && epoch > 0)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(epoch);
            return at < now ? now.AddSeconds(1) : (at > now.AddHours(1) ? now.AddHours(1) : at);
        }

        return now.AddMinutes(1);
    }

    private static GitHubIssue? ReadIssue(JsonElement root, string? etag)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var issueId)
            || !root.TryGetProperty("number", out var number) || number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out var issueNumber)
            || StringOrNull(root, "title") is not { } title
            || StringOrNull(root, "html_url") is not { } htmlUrl
            || StringOrNull(root, "state") is not { } state)
        {
            return null;
        }

        // GitHub says: use html_url, do not build links yourself. We also require it to be a github.com issue or
        // pull request address, which is what the link, the key and the owner/repo shown are taken from.
        var match = HtmlUrlPattern().Match(htmlUrl);
        if (!match.Success
            || !int.TryParse(match.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var urlNumber)
            || urlNumber != issueNumber)
        {
            return null;
        }

        var isPullRequest = root.TryGetProperty("pull_request", out var pr) && pr.ValueKind == JsonValueKind.Object;
        return new GitHubIssue(
            issueId,
            match.Groups[1].Value,
            match.Groups[2].Value,
            issueNumber,
            title,
            htmlUrl,
            string.Equals(state, "closed", StringComparison.OrdinalIgnoreCase) ? IssueState.Closed : IssueState.Open,
            isPullRequest ? IssueKind.PullRequest : IssueKind.Issue,
            StringOrNull(root, "body_html") ?? string.Empty,
            DateTimeOffset.TryParse(StringOrNull(root, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var updated) ? updated : null,
            etag);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub redirected an issue request somewhere other than an issue on the API host; not following")]
    private static partial void LogRedirectRefused(ILogger logger);
}
