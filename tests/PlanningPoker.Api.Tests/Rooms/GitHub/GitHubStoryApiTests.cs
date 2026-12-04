using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms.GitHub;

/// <summary>Adding a story from a GitHub link, and refreshing it, against the real API, SQL Server and a fake GitHub.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class GitHubStoryApiTests(SqlServerFixture sql)
{
    private const string Marker = "SECRETBODYMARKER";
    private const string Body = "<p>Needs <strong>" + Marker + "</strong></p><script>alert(1)</script>";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ adding

    [Fact]
    public async Task The_facilitator_adds_an_issue_from_its_link_and_the_story_keeps_a_sanitized_copy()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Fix the login page", Body);
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "https://github.com/fake-org/app/issues/12#issuecomment-5");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token);
        Assert.Equal(["Story 1", "Fix the login page"], change.Stories.Select(s => s.Title));
        var story = change.Stories[1];
        Assert.Equal(StoryStatus.Pending, story.Status);
        Assert.Equal(StorySource.GitHubIssue, story.Source);
        Assert.Equal("fake-org/app#12", story.ExternalKey);
        Assert.Equal("https://github.com/fake-org/app/issues/12", story.ExternalUrl);
        Assert.Equal(IssueState.Open, story.IssueState);
        Assert.Equal(IssueKind.Issue, story.IssueKind);
        Assert.True(story.HasBody);
        Assert.Equal(1, story.BodyVersion);
        Assert.False(story.BodyTruncated);
        Assert.Equal(GitHubFetchStatus.Ok, story.FetchStatus);
        Assert.NotNull(story.FetchedAt);
        Assert.Equal(change.Stories[0].Id, change.CurrentStoryId);

        // The request the server made: only a built address, the installation token, html+json, a pinned version.
        var request = Assert.Single(api.GitHub.IssueRequests);
        Assert.Equal("/repos/fake-org/app/issues/12", request.Path);
        Assert.StartsWith("Bearer ghs_fake", request.Authorization, StringComparison.Ordinal);
        Assert.Equal("application/vnd.github.html+json", request.Accept);
        Assert.Equal("2026-03-10", request.ApiVersion);
        Assert.Equal("planning-poker/1", request.UserAgent);
        Assert.Null(request.IfNoneMatch);

        await using var db = api.CreateDbContext();
        var row = await db.Stories.Include(s => s.Body).SingleAsync(s => s.Id == story.Id, Token);
        Assert.Equal("fake-org", row.GitHubOwner);
        Assert.Equal("app", row.GitHubRepo);
        Assert.Equal(12, row.IssueNumber);
        Assert.NotNull(row.GitHubIssueId);
        Assert.NotNull(row.IssueEtag);
        Assert.NotNull(row.IssueUpdatedAt);
        Assert.Equal(await db.Participants.Where(p => p.Id == ada.ParticipantId).Select(p => p.UserId).SingleAsync(Token), row.FetchedByUserId);
        Assert.Contains(Marker, row.Body!.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", row.Body.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_pull_request_and_the_owner_repo_shorthand_work_too()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 5, "Add retries", "<p>PR</p>", state: "closed", pullRequest: true);
        api.GitHub.AddIssue("app", 6, "Plain issue");
        using var facilitator = api.CreateClientFor(ada);

        using var pr = await AddAsync(facilitator, ada.Code, "https://github.com/fake-org/app/pull/5/files");
        using var shorthand = await AddAsync(facilitator, ada.Code, "fake-org/app#6");

        var prStory = (await ApiHarness.ReadAsync<StoriesChangedEvent>(pr, Token)).Stories.Single(s => s.ExternalKey == "fake-org/app#5");
        Assert.Equal(IssueKind.PullRequest, prStory.IssueKind);
        Assert.Equal(IssueState.Closed, prStory.IssueState);
        Assert.Equal("https://github.com/fake-org/app/pull/5", prStory.ExternalUrl);
        var plain = (await ApiHarness.ReadAsync<StoriesChangedEvent>(shorthand, Token)).Stories.Single(s => s.ExternalKey == "fake-org/app#6");
        Assert.False(plain.HasBody);
        Assert.Equal(0, plain.BodyVersion);
    }

    [Fact]
    public async Task A_long_title_is_cut_to_the_story_limit()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 1, new string('x', 300));
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#1");

        var title = (await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token)).Stories[1].Title;
        Assert.Equal(200, title.Length);
        Assert.EndsWith("…", title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_body_is_never_in_a_snapshot_a_page_a_response_or_a_hub_message()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Fix the login page", Body);
        using var facilitator = api.CreateClientFor(ada);
        var messages = new List<string>();
        await using var connection = api.CreateHubConnection(ada.Code, grace, HttpTransportType.LongPolling);
        var stories = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var snapshot = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<JsonElement>("Snapshot", p => snapshot.TrySetResult(p.GetRawText()));
        connection.On<JsonElement>("StoriesChanged", p =>
        {
            messages.Add(p.GetRawText());
            stories.TrySetResult(p.GetRawText());
        });
        await connection.StartAsync(Token);
        await snapshot.Task.WaitAsync(TimeSpan.FromSeconds(15), Token);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#12");
        response.EnsureSuccessStatusCode();
        var pushed = await stories.Task.WaitAsync(TimeSpan.FromSeconds(15), Token);

        using var graceClient = api.CreateClientFor(grace);
        var page = await (await ApiHarness.ListStoriesAsync(graceClient, ada.Code, "?tab=all", Token)).Content.ReadAsStringAsync(Token);
        var snapshotJson = await (await graceClient.GetAsync($"/api/rooms/{ada.Code}", Token)).Content.ReadAsStringAsync(Token);
        var addJson = await response.Content.ReadAsStringAsync(Token);
        foreach (var json in new[] { pushed, page, snapshotJson, addJson, await snapshot.Task })
        {
            Assert.DoesNotContain(Marker, json, StringComparison.Ordinal);
            Assert.DoesNotContain("bodyHtml", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<p>", json, StringComparison.Ordinal);
        }

        Assert.Contains("\"fake-org/app#12\"", pushed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Adding_the_same_issue_twice_is_refused_before_asking_github_again()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Fix the login page", Body);
        api.GitHub.AddIssue("app", 13, "Other");
        using var facilitator = api.CreateClientFor(ada);
        (await AddAsync(facilitator, ada.Code, "https://github.com/fake-org/app/issues/12")).EnsureSuccessStatusCode();
        (await AddAsync(facilitator, ada.Code, "fake-org/app#13")).EnsureSuccessStatusCode();
        var calls = api.GitHub.IssueRequests.Count;

        foreach (var again in new[]
        {
            "https://github.com/fake-org/app/issues/12",
            "FAKE-ORG/APP#12",
            "github.com/fake-org/app/pull/12/files",
            "https://www.github.com/Fake-Org/App/issues/12/",
        })
        {
            using var response = await AddAsync(facilitator, ada.Code, again);
            var problem = await ProblemAsync(response);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("urn:planning-poker:story-duplicate", problem.Type);
            Assert.Equal("Already in this room as story 2.", problem.Detail);
            Assert.Equal(2, problem.Extensions.GetProperty("position").GetInt32());
            Assert.NotEqual(Guid.Empty, problem.Extensions.GetProperty("storyId").GetGuid());
        }

        Assert.Equal(calls, api.GitHub.IssueRequests.Count);
        await using var db = api.CreateDbContext();
        Assert.Equal(3, await db.Stories.CountAsync(Token));
    }

    [Fact]
    public async Task A_renamed_repository_is_still_the_same_issue()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        var original = api.GitHub!.AddIssue("app", 12, "Fix the login page");
        using var facilitator = api.CreateClientFor(ada);
        (await AddAsync(facilitator, ada.Code, "fake-org/app#12")).EnsureSuccessStatusCode();
        var renamed = api.GitHub.AddIssue("app-renamed", 12, "Fix the login page");
        renamed.Id = original.Id;

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app-renamed#12");

        var problem = await ProblemAsync(response);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("urn:planning-poker:story-duplicate", problem.Type);
        await using var db = api.CreateDbContext();
        Assert.Equal(2, await db.Stories.CountAsync(Token));
    }

    [Fact]
    public async Task Only_the_facilitator_can_add_and_nothing_is_fetched_for_anyone_else()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Fix");
        var linus = await JoinAsync(api, ada.Code, "Linus", ParticipantRole.Observer);

        foreach (var who in new[] { grace, linus })
        {
            using var client = api.CreateClientFor(who);
            using var response = await AddAsync(client, ada.Code, "fake-org/app#12");
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using var signedOut = api.CreateSignedOutClient();
        using var anonymous = await AddAsync(signedOut, ada.Code, "fake-org/app#12");
        using var facilitator = api.CreateClientFor(ada);
        using var missing = await AddAsync(facilitator, "ZZZZZZ", "fake-org/app#12");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Empty(api.GitHub.IssueRequests);
    }

    [Fact]
    public async Task A_closed_room_refuses_new_stories()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Fix");
        using var facilitator = api.CreateClientFor(ada);
        await api.CloseRoomAsync(ada.Code, Token);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#12");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(api.GitHub.IssueRequests);
    }

    [Theory]
    [InlineData("https://github.com/other-org/app/issues/1", "Only issues in fake-org can be added.")]
    [InlineData("other-org/app#1", "Only issues in fake-org can be added.")]
    [InlineData("https://evil.example/fake-org/app/issues/1", "Only github.com issue links are supported.")]
    [InlineData("https://api.github.com/repos/fake-org/app/issues/1", "Only github.com issue links are supported.")]
    [InlineData("https://github.com/fake-org/app", "That is not a link to a GitHub issue or pull request.")]
    [InlineData("12", "Name the repository too")]
    [InlineData("", "Paste a link to a GitHub issue or pull request.")]
    [InlineData("https://github.com/fake-org/app/issues/1 https://github.com/fake-org/app/issues/2", "That is not a link")]
    public async Task A_link_that_is_not_one_of_ours_is_refused_with_a_reason_and_never_fetched(string link, string reason)
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, link);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Contains(reason, problem.Errors.GetProperty("Link")[0].GetString(), StringComparison.Ordinal);
        Assert.Empty(api.GitHub!.IssueRequests);
    }

    [Fact]
    public async Task A_missing_link_property_is_a_validation_error()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var empty = await facilitator.PostAsJsonAsync($"/api/rooms/{ada.Code}/stories/github", new { }, ApiHarness.Json, Token);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task A_repository_the_app_cannot_see_is_reported_as_not_found_or_not_installed()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("hidden", 3, "Secret").Mode = FakeIssueMode.NotFound;
        using var facilitator = api.CreateClientFor(ada);

        foreach (var link in new[] { "fake-org/hidden#3", "fake-org/never-existed#9" })
        {
            using var response = await AddAsync(facilitator, ada.Code, link);
            var problem = await ProblemAsync(response);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("urn:planning-poker:github-not-found", problem.Type);
            Assert.Contains("app is not installed on fake-org/", problem.Detail, StringComparison.Ordinal);
        }

        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Stories.CountAsync(Token));
    }

    [Fact]
    public async Task A_deleted_issue_is_gone()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 3, "Deleted").Mode = FakeIssueMode.Gone;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#3");

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Equal("urn:planning-poker:github-gone", (await ProblemAsync(response)).Type);
    }

    [Fact]
    public async Task GitHubs_own_rate_limit_is_reported_with_when_to_retry()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 3, "Busy").Mode = FakeIssueMode.RateLimited;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#3");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("urn:planning-poker:github-rate-limited", (await ProblemAsync(response)).Type);
        var retry = int.Parse(Assert.Single(response.Headers.GetValues("Retry-After")), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(retry, 1, 61);
    }

    [Fact]
    public async Task A_github_outage_is_a_bad_gateway()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 3, "Down").Mode = FakeIssueMode.ServerError;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#3");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("urn:planning-poker:github-unavailable", (await ProblemAsync(response)).Type);
    }

    [Fact]
    public async Task Without_the_app_key_the_feature_says_so()
    {
        var (api, ada, _) = await OpenAsync(withPrivateKey: false);
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#3");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("urn:planning-poker:github-not-configured", (await ProblemAsync(response)).Type);
    }

    [Fact]
    public async Task A_transferred_issue_is_followed_and_kept_under_its_new_name()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        var old = api.GitHub!.AddIssue("old", 4, "Moved");
        old.MovedTo = api.GitHub.AddIssue("new", 9, "Moved");
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/old#4");

        var story = (await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token)).Stories[1];
        Assert.Equal("fake-org/new#9", story.ExternalKey);
        using var again = await AddAsync(facilitator, ada.Code, "fake-org/new#9");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(["/repos/fake-org/old/issues/4", "/repos/fake-org/new/issues/9"], api.GitHub.IssueRequests.Select(r => r.Path));
    }

    [Fact]
    public async Task An_issue_transferred_out_of_the_organization_is_refused()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        var old = api.GitHub!.AddIssue("old", 4, "Moved");
        old.MovedTo = api.GitHub.AddIssue("elsewhere", 9, "Moved", owner: "other-org");
        using var facilitator = api.CreateClientFor(ada);

        using var response = await AddAsync(facilitator, ada.Code, "fake-org/old#4");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Only issues in fake-org", (await ProblemAsync(response)).Errors.GetProperty("Link")[0].GetString(), StringComparison.Ordinal);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Stories.CountAsync(Token));
    }

    [Fact]
    public async Task A_room_holds_at_most_500_stories()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 1, "One too many");
        await using (var db = api.CreateDbContext())
        {
            var room = await db.Rooms.SingleAsync(r => r.Code == ada.Code, Token);
            for (var i = 2; i <= 500; i++)
            {
                db.Stories.Add(new Story { Id = Guid.CreateVersion7(), RoomId = room.Id, Title = $"Story {i}", SortOrder = i, CurrentRound = 1, CreatedAt = DateTimeOffset.UtcNow });
            }

            await db.SaveChangesAsync(Token);
        }

        using var facilitator = api.CreateClientFor(ada);
        using var response = await AddAsync(facilitator, ada.Code, "fake-org/app#1");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("urn:planning-poker:story-limit", (await ProblemAsync(response)).Type);
        Assert.Empty(api.GitHub.IssueRequests);
    }

    [Fact]
    public async Task One_person_cannot_burn_the_shared_github_budget()
    {
        var (api, ada, _) = await OpenAsync(settings: new Dictionary<string, string?> { ["Security:RateLimits:GitHubFetchesPerUserPerMinute"] = "2" });
        await using var _ = api;
        for (var i = 1; i <= 3; i++)
        {
            api.GitHub!.AddIssue("app", i, $"Issue {i}");
        }

        using var facilitator = api.CreateClientFor(ada);
        (await AddAsync(facilitator, ada.Code, "fake-org/app#1")).EnsureSuccessStatusCode();
        (await AddAsync(facilitator, ada.Code, "fake-org/app#2")).EnsureSuccessStatusCode();
        using var third = await AddAsync(facilitator, ada.Code, "fake-org/app#3");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal("urn:planning-poker:github-fetch-limit", (await ProblemAsync(third)).Type);
        Assert.NotEmpty(third.Headers.GetValues("Retry-After"));
        Assert.Equal(2, api.GitHub!.IssueRequests.Count);
    }

    // ------------------------------------------------------------------ refresh

    [Fact]
    public async Task Refresh_sends_the_stored_etag_and_an_unchanged_issue_changes_nothing()
    {
        var (api, ada, _) = await OpenAsync(manualClock: true);
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Fix", Body);
        using var facilitator = api.CreateClientFor(ada);
        var story = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token)).Stories[1];
        api.Clock!.Advance(TimeSpan.FromMinutes(2));

        using var response = await RefreshAsync(facilitator, ada.Code, story.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshed = (await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token)).Stories[1];
        Assert.Equal(story.BodyVersion, refreshed.BodyVersion);
        Assert.Equal(story.Title, refreshed.Title);
        Assert.True(refreshed.FetchedAt > story.FetchedAt);
        await using var db = api.CreateDbContext();
        var row = await db.Stories.SingleAsync(s => s.Id == story.Id, Token);
        var second = api.GitHub.IssueRequests.Last();
        Assert.Equal(row.IssueEtag, second.IfNoneMatch);
        Assert.NotNull(second.IfNoneMatch);
        Assert.Equal(1, row.BodyVersion);
    }

    [Fact]
    public async Task Refresh_picks_up_a_changed_title_state_and_body_and_bumps_the_body_version_once()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        using var facilitator = api.CreateClientFor(ada);
        var story = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token)).Stories[1];

        issue.Edit(title: "Fix it properly", bodyHtml: "<p>New plan</p>", state: "closed");
        using var response = await RefreshAsync(facilitator, ada.Code, story.Id);

        var refreshed = (await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token)).Stories[1];
        Assert.Equal("Fix it properly", refreshed.Title);
        Assert.Equal(IssueState.Closed, refreshed.IssueState);
        Assert.Equal(2, refreshed.BodyVersion);
        await using var db = api.CreateDbContext();
        Assert.Equal("<p>New plan</p>", (await db.StoryBodies.SingleAsync(b => b.StoryId == story.Id, Token)).Html);

        // Only the state changed: the body version stays.
        issue.Edit(state: "open");
        var later = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await RefreshAsync(facilitator, ada.Code, story.Id), Token)).Stories[1];
        Assert.Equal(IssueState.Open, later.IssueState);
        Assert.Equal(2, later.BodyVersion);
    }

    [Fact]
    public async Task Refresh_tells_the_room_when_the_issue_changed()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        using var facilitator = api.CreateClientFor(ada);
        var story = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token)).Stories[1];
        await using var connection = api.CreateHubConnection(ada.Code, grace, HttpTransportType.LongPolling);
        var seen = new TaskCompletionSource<StoriesChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var snapshot = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<JsonElement>("Snapshot", _ => snapshot.TrySetResult());
        connection.On<StoriesChangedEvent>("StoriesChanged", e => seen.TrySetResult(e));
        await connection.StartAsync(Token);
        await snapshot.Task.WaitAsync(TimeSpan.FromSeconds(15), Token);

        issue.Edit(title: "Renamed on GitHub");
        (await RefreshAsync(facilitator, ada.Code, story.Id)).EnsureSuccessStatusCode();

        var pushed = await seen.Task.WaitAsync(TimeSpan.FromSeconds(15), Token);
        Assert.Equal("Renamed on GitHub", pushed.Stories[1].Title);
    }

    [Fact]
    public async Task Refresh_follows_a_renamed_repository()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        var issue = api.GitHub!.AddIssue("app", 12, "Fix");
        using var facilitator = api.CreateClientFor(ada);
        var story = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token)).Stories[1];
        var renamed = api.GitHub.AddIssue("app-v2", 12, "Fix");
        renamed.Id = issue.Id;
        issue.MovedTo = renamed;

        var refreshed = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await RefreshAsync(facilitator, ada.Code, story.Id), Token)).Stories[1];

        Assert.Equal("fake-org/app-v2#12", refreshed.ExternalKey);
        Assert.Equal("https://github.com/fake-org/app-v2/issues/12", refreshed.ExternalUrl);
    }

    [Fact]
    public async Task When_the_issue_disappears_the_body_goes_and_the_title_stays_and_it_comes_back_with_the_issue()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        using var facilitator = api.CreateClientFor(ada);
        var story = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token)).Stories[1];

        issue.Mode = FakeIssueMode.NotFound;
        using var hidden = await RefreshAsync(facilitator, ada.Code, story.Id);

        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal("urn:planning-poker:github-not-found", (await ProblemAsync(hidden)).Type);
        await using (var db = api.CreateDbContext())
        {
            var row = await db.Stories.SingleAsync(s => s.Id == story.Id, Token);
            Assert.Equal("Fix", row.Title);
            Assert.False(row.HasBody);
            Assert.Equal(2, row.BodyVersion);
            Assert.Equal(GitHubFetchStatus.NotFound, row.FetchStatus);
            Assert.Null(row.IssueEtag);
            Assert.Empty(await db.StoryBodies.Where(b => b.StoryId == story.Id).ToListAsync(Token));
        }

        issue.Mode = FakeIssueMode.Gone;
        using var gone = await RefreshAsync(facilitator, ada.Code, story.Id);
        Assert.Equal(HttpStatusCode.Gone, gone.StatusCode);
        await using (var db = api.CreateDbContext())
        {
            Assert.Equal(GitHubFetchStatus.Gone, (await db.Stories.SingleAsync(s => s.Id == story.Id, Token)).FetchStatus);
        }

        issue.Mode = FakeIssueMode.Normal;
        var restored = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await RefreshAsync(facilitator, ada.Code, story.Id), Token)).Stories[1];
        Assert.True(restored.HasBody);
        Assert.Equal(GitHubFetchStatus.Ok, restored.FetchStatus);
        Assert.Equal(3, restored.BodyVersion);
        Assert.Null(api.GitHub.IssueRequests.Last().IfNoneMatch);
    }

    [Fact]
    public async Task A_rate_limited_refresh_keeps_what_is_stored()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        using var facilitator = api.CreateClientFor(ada);
        var story = (await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token)).Stories[1];

        issue.Mode = FakeIssueMode.RateLimited;
        using var limited = await RefreshAsync(facilitator, ada.Code, story.Id);
        issue.Mode = FakeIssueMode.ServerError;
        using var down = await RefreshAsync(facilitator, ada.Code, story.Id);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(HttpStatusCode.BadGateway, down.StatusCode);
        await using var db = api.CreateDbContext();
        var row = await db.Stories.SingleAsync(s => s.Id == story.Id, Token);
        Assert.True(row.HasBody);
        Assert.Equal(GitHubFetchStatus.Ok, row.FetchStatus);
        Assert.Equal(1, row.BodyVersion);
    }

    [Fact]
    public async Task Refresh_is_for_the_facilitator_and_for_github_stories_in_this_room()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Fix");
        using var facilitator = api.CreateClientFor(ada);
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token);
        var github = change.Stories[1];
        var manual = change.Stories[0];
        var calls = api.GitHub.IssueRequests.Count;

        using var graceClient = api.CreateClientFor(grace);
        using var byVoter = await RefreshAsync(graceClient, ada.Code, github.Id);
        using var typedIn = await RefreshAsync(facilitator, ada.Code, manual.Id);
        using var unknown = await RefreshAsync(facilitator, ada.Code, Guid.NewGuid());
        using var signedOut = api.CreateSignedOutClient();
        using var anonymous = await RefreshAsync(signedOut, ada.Code, github.Id);

        Assert.Equal(HttpStatusCode.Forbidden, byVoter.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, typedIn.StatusCode);
        Assert.Equal("urn:planning-poker:not-a-github-story", (await ProblemAsync(typedIn)).Type);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(calls, api.GitHub.IssueRequests.Count);

        await api.CloseRoomAsync(ada.Code, Token);
        using var closed = await RefreshAsync(facilitator, ada.Code, github.Id);
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        Assert.Equal(calls, api.GitHub.IssueRequests.Count);
    }

    // ------------------------------------------------------------------ refresh on select

    [Fact]
    public async Task Selecting_a_stale_github_story_checks_it_again_and_a_fresh_one_is_left_alone()
    {
        var (api, ada, _) = await OpenAsync(manualClock: true);
        await using var _ = api;
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        using var facilitator = api.CreateClientFor(ada);
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token);
        var github = change.Stories[1];
        var first = change.Stories[0];

        // Fresh: selecting makes no call.
        api.Clock!.Advance(TimeSpan.FromMinutes(4));
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, github.Id, Token)).EnsureSuccessStatusCode();
        Assert.Single(api.GitHub.IssueRequests);

        // Stale and changed: one conditional request, and the answer already shows the new title.
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, first.Id, Token)).EnsureSuccessStatusCode();
        api.Clock.Advance(TimeSpan.FromMinutes(6));
        issue.Edit(title: "Fix (edited on GitHub)", bodyHtml: "<p>v2</p>");
        using var stale = await ApiHarness.SelectStoryAsync(facilitator, ada.Code, github.Id, Token);
        var selected = await ApiHarness.ReadAsync<StoriesChangedEvent>(stale, Token);
        Assert.Equal(2, api.GitHub.IssueRequests.Count);
        Assert.NotNull(api.GitHub.IssueRequests.Last().IfNoneMatch);
        Assert.Equal(github.Id, selected.CurrentStoryId);
        Assert.Equal("Fix (edited on GitHub)", selected.Stories.Single(s => s.Id == github.Id).Title);
        Assert.Equal(2, selected.Stories.Single(s => s.Id == github.Id).BodyVersion);

        // Stale and unchanged: a conditional request that costs nothing, and the select is still fine.
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, first.Id, Token)).EnsureSuccessStatusCode();
        api.Clock.Advance(TimeSpan.FromMinutes(6));
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, github.Id, Token)).EnsureSuccessStatusCode();
        Assert.Equal(3, api.GitHub.IssueRequests.Count);
        await using var db = api.CreateDbContext();
        Assert.Equal(2, (await db.Stories.SingleAsync(s => s.Id == github.Id, Token)).BodyVersion);

        // A typed-in story never calls GitHub.
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, first.Id, Token)).EnsureSuccessStatusCode();
        Assert.Equal(3, api.GitHub.IssueRequests.Count);
    }

    [Fact]
    public async Task A_github_failure_never_breaks_selecting_and_is_not_retried_every_click()
    {
        var (api, ada, _) = await OpenAsync(manualClock: true);
        await using var _ = api;
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        using var facilitator = api.CreateClientFor(ada);
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(await AddAsync(facilitator, ada.Code, "fake-org/app#12"), Token);
        var github = change.Stories[1];
        var first = change.Stories[0];
        api.Clock!.Advance(TimeSpan.FromMinutes(6));
        issue.Mode = FakeIssueMode.ServerError;

        for (var i = 0; i < 3; i++)
        {
            using var selected = await ApiHarness.SelectStoryAsync(facilitator, ada.Code, github.Id, Token);
            Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
            (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, first.Id, Token)).EnsureSuccessStatusCode();
        }

        Assert.Equal(2, api.GitHub.IssueRequests.Count);
        api.Clock.Advance(TimeSpan.FromSeconds(61));
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, github.Id, Token)).EnsureSuccessStatusCode();
        Assert.Equal(3, api.GitHub.IssueRequests.Count);
        await using var db = api.CreateDbContext();
        Assert.True((await db.Stories.SingleAsync(s => s.Id == github.Id, Token)).HasBody);
    }

    // ------------------------------------------------------------------ plumbing

    private async Task<(ApiHarness Api, ParticipantSessionResponse Ada, ParticipantSessionResponse Grace)> OpenAsync(
        bool manualClock = false,
        bool withPrivateKey = true,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var api = await ApiHarness.StartAsync(sql, settings: settings, manualClock: manualClock, withPrivateKey: withPrivateKey);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        return (api, ada, grace);
    }

    private static async Task<ParticipantSessionResponse> JoinAsync(
        ApiHarness api,
        string code,
        string name,
        ParticipantRole role = ParticipantRole.Voter)
    {
        using var client = api.CreateUser(name);
        using var response = await ApiHarness.JoinAsync(client, code, new { displayName = name, role }, Token);
        response.EnsureSuccessStatusCode();
        return await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token);
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, string code, string link) =>
        client.PostAsJsonAsync($"/api/rooms/{code}/stories/github", new { link }, ApiHarness.Json, Token);

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string code, Guid storyId) =>
        client.PostAsync($"/api/rooms/{code}/stories/{storyId}/refresh", content: null, Token);

    private static async Task<ProblemBody> ProblemAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync(Token);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement.Clone();
        return new ProblemBody(
            root.TryGetProperty("type", out var type) ? type.GetString() : null,
            root.TryGetProperty("detail", out var detail) ? detail.GetString() : null,
            root,
            root.TryGetProperty("errors", out var errors) ? errors : default);
    }

    private sealed record ProblemBody(string? Type, string? Detail, JsonElement Extensions, JsonElement Errors);
}
