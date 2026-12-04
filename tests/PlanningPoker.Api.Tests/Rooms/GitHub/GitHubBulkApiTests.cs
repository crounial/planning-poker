using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms.GitHub;

/// <summary>Adding many GitHub links at once, the room's default repository, and the key and link in history and export.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class GitHubBulkApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ bulk add

    [Fact]
    public async Task Links_are_added_one_at_a_time_in_the_order_pasted_with_a_result_each_and_the_room_hears_each_story()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        for (var i = 1; i <= 5; i++)
        {
            api.GitHub!.AddIssue("app", i, $"Issue {i}");
        }

        using var facilitator = api.CreateClientFor(ada);
        var heard = new List<int>();
        await using var connection = api.CreateHubConnection(ada.Code, grace);
        connection.On<JsonElement>("StoriesChanged", change => heard.Add(change.GetProperty("stories").GetArrayLength()));
        await connection.StartAsync(Token);

        // Pasted in a deliberately scrambled order.
        var links = new[]
        {
            "https://github.com/fake-org/app/issues/4",
            "fake-org/app#2",
            "https://github.com/fake-org/app/pull/5/files",
            "github.com/fake-org/app/issues/1",
            "fake-org/app#3",
        };
        using var response = await BulkAsync(facilitator, ada.Code, links);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(response, Token);
        Assert.Equal(5, bulk.Added);
        Assert.Equal(links, bulk.Results.Select(r => r.Input));
        Assert.All(bulk.Results, r => Assert.Equal(BulkLinkStatus.Added, r.Status));
        Assert.Equal(["Issue 4", "Issue 2", "Issue 5", "Issue 1", "Issue 3"], bulk.Results.Select(r => r.Title));
        Assert.Equal(
            ["fake-org/app#4", "fake-org/app#2", "fake-org/app#5", "fake-org/app#1", "fake-org/app#3"],
            bulk.Results.Select(r => r.Key));
        Assert.Equal(
            ["Story 1", "Issue 4", "Issue 2", "Issue 5", "Issue 1", "Issue 3"],
            bulk.Change!.Stories.Select(s => s.Title));
        Assert.Equal(
            ["fake-org/app#4", "fake-org/app#2", "fake-org/app#5", "fake-org/app#1", "fake-org/app#3"],
            api.GitHub!.IssueRequests.Select(r => $"fake-org/app#{r.Path[(r.Path.LastIndexOf('/') + 1)..]}"));

        // The list grew by one story per message, so a board fills while the request is still running.
        await WaitUntilAsync(() => heard.Count >= 5);
        Assert.Equal([2, 3, 4, 5, 6], heard);
    }

    [Fact]
    public async Task Duplicates_in_the_paste_and_in_the_room_are_refused_and_cost_no_github_call()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 1, "One");
        api.GitHub.AddIssue("app", 2, "Two");
        using var facilitator = api.CreateClientFor(ada);
        (await AddOneAsync(facilitator, ada.Code, "fake-org/app#1")).EnsureSuccessStatusCode();

        var links = new[]
        {
            "https://github.com/fake-org/app/issues/1", // already a story of the room
            "fake-org/app#2",
            "https://github.com/FAKE-ORG/App/issues/2#issuecomment-9", // the same issue again, other spelling
            "fake-org/app#2",
        };
        using var response = await BulkAsync(facilitator, ada.Code, links);

        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(response, Token);
        Assert.Equal(
            [BulkLinkStatus.Duplicate, BulkLinkStatus.Added, BulkLinkStatus.Duplicate, BulkLinkStatus.Duplicate],
            bulk.Results.Select(r => r.Status));
        Assert.Equal(1, bulk.Added);
        Assert.Equal(2, bulk.Results[0].Position);
        Assert.Equal("Already in this room as story 2.", bulk.Results[0].Message);
        Assert.Equal(3, bulk.Results[2].Position);
        Assert.Equal(bulk.Results[1].StoryId, bulk.Results[2].StoryId);
        Assert.Equal(2, api.GitHub.IssueRequests.Count); // #1 earlier, #2 once
        await using var db = api.CreateDbContext();
        Assert.Equal(3, await db.Stories.CountAsync(Token));
    }

    [Fact]
    public async Task One_bad_link_does_not_stop_the_rest_and_each_failure_says_why()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 1, "Fine");
        api.GitHub.AddIssue("app", 2, "Hidden").Mode = FakeIssueMode.NotFound;
        api.GitHub.AddIssue("app", 3, "Deleted").Mode = FakeIssueMode.Gone;
        api.GitHub.AddIssue("app", 4, "Also fine");
        api.GitHub.AddIssue("app", 5, "Elsewhere", owner: "other-org");
        using var facilitator = api.CreateClientFor(ada);

        var links = new[]
        {
            "fake-org/app#1",
            "fake-org/app#2",
            "fake-org/app#3",
            "not a link",
            "https://gitlab.com/o/r/issues/1",
            "other-org/app#5",
            "fake-org/app#4",
        };
        using var response = await BulkAsync(facilitator, ada.Code, links);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(response, Token);
        Assert.Equal(
            [
                BulkLinkStatus.Added,
                BulkLinkStatus.NotFound,
                BulkLinkStatus.Gone,
                BulkLinkStatus.Invalid,
                BulkLinkStatus.Invalid,
                BulkLinkStatus.Invalid,
                BulkLinkStatus.Added,
            ],
            bulk.Results.Select(r => r.Status));
        Assert.Contains("not installed on fake-org/app", bulk.Results[1].Message, StringComparison.Ordinal);
        Assert.Contains("deleted", bulk.Results[2].Message, StringComparison.Ordinal);
        Assert.Equal("Only github.com issue links are supported.", bulk.Results[4].Message);
        Assert.Equal("Only issues in fake-org can be added.", bulk.Results[5].Message);
        Assert.Equal(2, bulk.Added);
        Assert.Equal(["Story 1", "Fine", "Also fine"], bulk.Change!.Stories.Select(s => s.Title));
    }

    [Fact]
    public async Task A_link_that_failed_is_not_asked_again_when_it_appears_twice_in_a_paste()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 2, "Hidden").Mode = FakeIssueMode.NotFound;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await BulkAsync(facilitator, ada.Code, ["fake-org/app#2", "https://github.com/fake-org/app/issues/2"]);

        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(response, Token);
        Assert.All(bulk.Results, r => Assert.Equal(BulkLinkStatus.NotFound, r.Status));
        Assert.Equal("https://github.com/fake-org/app/issues/2", bulk.Results[1].Input);
        Assert.Single(api.GitHub.IssueRequests);
        Assert.Null(bulk.Change);
    }

    [Fact]
    public async Task Fifty_links_work_in_one_request_and_a_fifty_first_is_refused()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        for (var i = 1; i <= 51; i++)
        {
            api.GitHub!.AddIssue("app", i, $"Issue {i}");
        }

        using var facilitator = api.CreateClientFor(ada);
        string[] Links(int count) => [.. Enumerable.Range(1, count).Select(i => $"fake-org/app#{i}")];

        using var tooMany = await BulkAsync(facilitator, ada.Code, Links(51));
        using var none = await BulkAsync(facilitator, ada.Code, []);
        using var both = await facilitator.PostAsJsonAsync(
            $"/api/rooms/{ada.Code}/stories/github", new { link = "fake-org/app#1", links = new[] { "fake-org/app#2" } }, ApiHarness.Json, Token);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Empty(api.GitHub!.IssueRequests);

        using var fifty = await BulkAsync(facilitator, ada.Code, Links(50));

        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(fifty, Token);
        Assert.Equal(50, bulk.Added);
        Assert.Equal(
            Enumerable.Range(1, 50).Select(i => $"Issue {i}"),
            bulk.Change!.Stories.Skip(1).Select(s => s.Title));
    }

    [Fact]
    public async Task Our_own_rate_limit_stops_the_run_midway_and_a_retry_adds_the_rest_after_what_landed()
    {
        var (api, ada, _) = await OpenAsync(
            manualClock: true,
            settings: new Dictionary<string, string?> { ["Security:RateLimits:GitHubFetchesPerUserPerMinute"] = "3" });
        await using var _ = api;
        for (var i = 1; i <= 6; i++)
        {
            api.GitHub!.AddIssue("app", i, $"Issue {i}");
        }

        using var facilitator = api.CreateClientFor(ada);
        var links = Enumerable.Range(1, 6).Select(i => $"fake-org/app#{i}").ToArray();

        using var first = await BulkAsync(facilitator, ada.Code, links);

        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(first, Token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(3, bulk.Added);
        Assert.Equal(
            [BulkLinkStatus.Added, BulkLinkStatus.Added, BulkLinkStatus.Added, BulkLinkStatus.RateLimited, BulkLinkStatus.RateLimited, BulkLinkStatus.RateLimited],
            bulk.Results.Select(r => r.Status));
        Assert.All(bulk.Results.Skip(3), r =>
        {
            Assert.StartsWith("Not tried yet:", r.Message, StringComparison.Ordinal);
            Assert.InRange(r.RetryAfterSeconds ?? 0, 1, 61);
        });
        Assert.Equal(3, api.GitHub!.IssueRequests.Count);

        api.Clock!.Advance(TimeSpan.FromSeconds(61));
        using var retry = await BulkAsync(facilitator, ada.Code, links[3..]);

        var again = await ApiHarness.ReadAsync<BulkAddResponse>(retry, Token);
        Assert.Equal(3, again.Added);
        Assert.Equal(
            ["Story 1", "Issue 1", "Issue 2", "Issue 3", "Issue 4", "Issue 5", "Issue 6"],
            again.Change!.Stories.Select(s => s.Title));
    }

    [Fact]
    public async Task Githubs_own_limit_and_an_outage_stop_the_run_instead_of_hammering_it()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 1, "One");
        api.GitHub.AddIssue("app", 2, "Limited").Mode = FakeIssueMode.RateLimited;
        for (var i = 3; i <= 5; i++)
        {
            api.GitHub.AddIssue("app", i, $"Issue {i}");
        }

        using var facilitator = api.CreateClientFor(ada);
        using var limited = await BulkAsync(facilitator, ada.Code, [.. Enumerable.Range(1, 5).Select(i => $"fake-org/app#{i}")]);

        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(limited, Token);
        Assert.Equal(
            [BulkLinkStatus.Added, BulkLinkStatus.RateLimited, BulkLinkStatus.RateLimited, BulkLinkStatus.RateLimited, BulkLinkStatus.RateLimited],
            bulk.Results.Select(r => r.Status));
        Assert.Equal(2, api.GitHub.IssueRequests.Count);

        // An outage: two failures in a row and the rest are not tried.
        var (api2, ada2, _) = await OpenAsync();
        await using var _2 = api2;
        for (var i = 1; i <= 4; i++)
        {
            api2.GitHub!.AddIssue("app", i, $"Issue {i}").Mode = FakeIssueMode.ServerError;
        }

        using var facilitator2 = api2.CreateClientFor(ada2);
        using var outage = await BulkAsync(facilitator2, ada2.Code, [.. Enumerable.Range(1, 4).Select(i => $"fake-org/app#{i}")]);

        var down = await ApiHarness.ReadAsync<BulkAddResponse>(outage, Token);
        Assert.All(down.Results, r => Assert.Equal(BulkLinkStatus.Error, r.Status));
        Assert.StartsWith("Not tried:", down.Results[3].Message, StringComparison.Ordinal);
        Assert.Equal(2, api2.GitHub!.IssueRequests.Count(r => r.Path.Contains("/issues/", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Only_the_facilitator_can_bulk_add_and_not_in_a_closed_room()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 1, "One");
        using var voter = api.CreateClientFor(grace);
        using var facilitator = api.CreateClientFor(ada);

        using var refused = await BulkAsync(voter, ada.Code, ["fake-org/app#1"]);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        await api.CloseRoomAsync(ada.Code, Token);
        using var closed = await BulkAsync(facilitator, ada.Code, ["fake-org/app#1"]);
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        Assert.Empty(api.GitHub.IssueRequests);
    }

    // ------------------------------------------------------------------ default repository

    [Fact]
    public async Task A_default_repository_makes_hash_numbers_work_in_one_add_and_in_a_paste()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 12, "Twelve");
        api.GitHub.AddIssue("app", 13, "Thirteen");
        api.GitHub.AddIssue("app", 14, "Fourteen");
        using var facilitator = api.CreateClientFor(ada);
        var heard = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = api.CreateHubConnection(ada.Code, grace);
        connection.On<GitHubRepositoryChangedEvent>("GitHubRepositoryChanged", change => heard.TrySetResult(change.Repository));
        await connection.StartAsync(Token);

        using var withoutOne = await AddOneAsync(facilitator, ada.Code, "#12");
        Assert.Equal(HttpStatusCode.BadRequest, withoutOne.StatusCode);
        Assert.Contains("default repository", await withoutOne.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);

        using var set = await SetRepositoryAsync(facilitator, ada.Code, "https://github.com/fake-org/app/");
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal("fake-org/app", (await ApiHarness.ReadAsync<GitHubRepositoryChangedEvent>(set, Token)).Repository);
        Assert.Equal("fake-org/app", await heard.Task.WaitAsync(TimeSpan.FromSeconds(15), Token));

        using var snapshot = await facilitator.GetAsync($"/api/rooms/{ada.Code}", Token);
        Assert.Equal("fake-org/app", (await ApiHarness.ReadAsync<RoomSnapshot>(snapshot, Token)).Room.DefaultGitHubRepository);

        (await AddOneAsync(facilitator, ada.Code, "#12")).EnsureSuccessStatusCode();
        using var paste = await BulkAsync(facilitator, ada.Code, ["13", "#14", "#12", "fake-org/app#13"]);
        var bulk = await ApiHarness.ReadAsync<BulkAddResponse>(paste, Token);
        Assert.Equal(
            [BulkLinkStatus.Added, BulkLinkStatus.Added, BulkLinkStatus.Duplicate, BulkLinkStatus.Duplicate],
            bulk.Results.Select(r => r.Status));
        Assert.Equal(["Story 1", "Twelve", "Thirteen", "Fourteen"], bulk.Change!.Stories.Select(s => s.Title));

        // Cleared again: a bare number is refused once more.
        using var cleared = await SetRepositoryAsync(facilitator, ada.Code, "");
        Assert.Null((await ApiHarness.ReadAsync<GitHubRepositoryChangedEvent>(cleared, Token)).Repository);
        using var afterwards = await AddOneAsync(facilitator, ada.Code, "#99");
        Assert.Equal(HttpStatusCode.BadRequest, afterwards.StatusCode);
    }

    [Theory]
    [InlineData("app", "fake-org/app")]
    [InlineData("fake-org/App", "fake-org/App")]
    [InlineData("github.com/fake-org/app", "fake-org/app")]
    [InlineData("https://www.github.com/fake-org/app", "fake-org/app")]
    public async Task The_default_repository_can_be_written_several_ways(string typed, string stored)
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await SetRepositoryAsync(facilitator, ada.Code, typed);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(stored, await db.Rooms.Where(r => r.Code == ada.Code).Select(r => r.DefaultGitHubRepository).SingleAsync(Token));
    }

    [Theory]
    [InlineData("other-org/app")]
    [InlineData("https://github.com/other-org/app")]
    [InlineData("https://gitlab.com/fake-org/app")]
    [InlineData("fake-org/app/issues")]
    [InlineData("a b")]
    [InlineData("..")]
    public async Task A_default_repository_outside_the_organization_or_not_a_repository_is_refused(string typed)
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var response = await SetRepositoryAsync(facilitator, ada.Code, typed);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Null(await db.Rooms.Where(r => r.Code == ada.Code).Select(r => r.DefaultGitHubRepository).SingleAsync(Token));
    }

    [Fact]
    public async Task Only_the_facilitator_sets_the_default_repository_and_not_in_a_closed_room()
    {
        var (api, ada, grace) = await OpenAsync();
        await using var _ = api;
        using var voter = api.CreateClientFor(grace);
        using var facilitator = api.CreateClientFor(ada);

        using var refused = await SetRepositoryAsync(voter, ada.Code, "app");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        await api.CloseRoomAsync(ada.Code, Token);
        using var closed = await SetRepositoryAsync(facilitator, ada.Code, "app");
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
    }

    // ------------------------------------------------------------------ history and export

    [Fact]
    public async Task History_and_both_exports_carry_the_issue_key_and_link()
    {
        var (api, ada, _) = await OpenAsync();
        await using var _ = api;
        api.GitHub!.AddIssue("app", 7, "=cmd|' /C calc'!A0");
        using var facilitator = api.CreateClientFor(ada);
        (await AddOneAsync(facilitator, ada.Code, "fake-org/app#7")).EnsureSuccessStatusCode();

        using var history = await ApiHarness.GetHistoryAsync(facilitator, ada.Code, Token);
        var read = await ApiHarness.ReadAsync<RoomHistory>(history, Token);
        Assert.Null(read.Stories[0].ExternalKey);
        Assert.Null(read.Stories[0].ExternalUrl);
        Assert.Equal("fake-org/app#7", read.Stories[1].ExternalKey);
        Assert.Equal("https://github.com/fake-org/app/issues/7", read.Stories[1].ExternalUrl);

        using var json = await ApiHarness.ExportJsonAsync(facilitator, ada.Code, Token);
        var exported = await json.Content.ReadAsStringAsync(Token);
        Assert.Contains("\"externalKey\": \"fake-org/app#7\"", exported, StringComparison.Ordinal);
        Assert.Contains("\"externalUrl\": \"https://github.com/fake-org/app/issues/7\"", exported, StringComparison.Ordinal);

        using var csv = await ApiHarness.ExportCsvAsync(facilitator, ada.Code, Token);
        var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Token)).TrimStart('\uFEFF');
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("StoryTitle,StoryKey,StoryUrl,StoryDescription", lines[0], StringComparison.Ordinal);
        Assert.Contains(",fake-org/app#7,https://github.com/fake-org/app/issues/7,", lines[2], StringComparison.Ordinal);
        // A manual story has empty cells there, and a title that looks like a formula is still guarded.
        Assert.Contains("Story 1,,,", lines[1], StringComparison.Ordinal);
        Assert.Contains("'=cmd", lines[2], StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ plumbing

    private async Task<(ApiHarness Api, ParticipantSessionResponse Ada, ParticipantSessionResponse Grace)> OpenAsync(
        bool manualClock = false,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var api = await ApiHarness.StartAsync(sql, settings: settings, manualClock: manualClock, withPrivateKey: true);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var graceClient = api.CreateUser("Grace");
        using var joined = await ApiHarness.JoinAsync(graceClient, ada.Code, new { displayName = "Grace", role = ParticipantRole.Voter }, Token);
        joined.EnsureSuccessStatusCode();
        return (api, ada, await ApiHarness.ReadAsync<ParticipantSessionResponse>(joined, Token));
    }

    private static Task<HttpResponseMessage> BulkAsync(HttpClient client, string code, string[] links) =>
        client.PostAsJsonAsync($"/api/rooms/{code}/stories/github", new { links }, ApiHarness.Json, Token);

    private static Task<HttpResponseMessage> AddOneAsync(HttpClient client, string code, string link) =>
        client.PostAsJsonAsync($"/api/rooms/{code}/stories/github", new { link }, ApiHarness.Json, Token);

    private static Task<HttpResponseMessage> SetRepositoryAsync(HttpClient client, string code, string repository) =>
        client.PutAsJsonAsync($"/api/rooms/{code}/github-repository", new { repository }, ApiHarness.Json, Token);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var until = DateTimeOffset.UtcNow.AddSeconds(30);
        while (!condition() && DateTimeOffset.UtcNow < until)
        {
            await Task.Delay(25, Token);
        }

        Assert.True(condition(), "the room never heard it");
    }
}
