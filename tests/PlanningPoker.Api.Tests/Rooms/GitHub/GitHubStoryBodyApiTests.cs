using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms.GitHub;

/// <summary>Reading the stored description of a GitHub story: who may, the ETag, and what an empty or gone issue looks like.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class GitHubStoryBodyApiTests(SqlServerFixture sql)
{
    private const string Marker = "SHARED-DESCRIPTION-MARKER";
    private const string Body = "<p>Needs <strong>" + Marker + "</strong></p><script>alert(1)</script><img src=\"https://example.com/x.png\" alt=\"shot\">";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Everyone_in_the_room_gets_the_same_sanitized_description()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        api.GitHub!.AddIssue("app", 12, "Fix the login page", Body);
        var (ada, story) = await AddStoryAsync(api, "fake-org/app#12");
        var grace = await JoinAsync(api, ada.Code, "Grace", ParticipantRole.Voter);
        var linus = await JoinAsync(api, ada.Code, "Linus", ParticipantRole.Observer);

        var bodies = new List<StoryBodyResponse>();
        foreach (var who in new[] { ada, grace, linus })
        {
            using var client = api.CreateClientFor(who);
            using var response = await GetBodyAsync(client, ada.Code, story.Id);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("\"1\"", response.Headers.ETag?.Tag);
            Assert.True(response.Headers.CacheControl is { Private: true, NoCache: true, NoStore: false });
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            bodies.Add(await ApiHarness.ReadAsync<StoryBodyResponse>(response, Token));
        }

        Assert.All(bodies, body =>
        {
            Assert.Equal(story.Id, body.StoryId);
            Assert.Equal(1, body.BodyVersion);
            Assert.False(body.Truncated);
            Assert.Contains(Marker, body.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("<script", body.Html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<img", body.Html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("open on GitHub", body.Html, StringComparison.Ordinal);
        });
        Assert.Single(bodies.Select(b => b.Html).Distinct());
    }

    [Fact]
    public async Task Reading_never_asks_github_and_a_matching_etag_is_answered_304_until_the_issue_changes()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        var (ada, story) = await AddStoryAsync(api, "fake-org/app#12");
        var githubCalls = api.GitHub.IssueRequests.Count;
        using var client = api.CreateClientFor(ada);

        using var again = await GetBodyAsync(client, ada.Code, story.Id, ifNoneMatch: "\"1\"");
        using var weak = await GetBodyAsync(client, ada.Code, story.Id, ifNoneMatch: "W/\"1\"");
        using var other = await GetBodyAsync(client, ada.Code, story.Id, ifNoneMatch: "\"7\", \"9\"");

        Assert.Equal(HttpStatusCode.NotModified, again.StatusCode);
        Assert.Equal("\"1\"", again.Headers.ETag?.Tag);
        Assert.Equal(HttpStatusCode.NotModified, weak.StatusCode);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);

        issue.Edit(bodyHtml: "<p>A new plan</p>");
        using var refreshed = await client.PostAsync($"/api/rooms/{ada.Code}/stories/{story.Id}/refresh", content: null, Token);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        using var changed = await GetBodyAsync(client, ada.Code, story.Id, ifNoneMatch: "\"1\"");

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("\"2\"", changed.Headers.ETag?.Tag);
        Assert.Contains("A new plan", (await ApiHarness.ReadAsync<StoryBodyResponse>(changed, Token)).Html, StringComparison.Ordinal);
        Assert.Equal(githubCalls + 1, api.GitHub.IssueRequests.Count);
    }

    [Fact]
    public async Task Only_participants_of_that_room_can_read_it()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        api.GitHub!.AddIssue("app", 12, "Fix", Body);
        var (ada, story) = await AddStoryAsync(api, "fake-org/app#12");

        using var stranger = api.CreateUser("Mallory");
        using var notInRoom = await GetBodyAsync(stranger, ada.Code, story.Id);
        using var signedOut = api.CreateSignedOutClient();
        using var anonymous = await GetBodyAsync(signedOut, ada.Code, story.Id);

        Assert.Equal(HttpStatusCode.Forbidden, notInRoom.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.DoesNotContain(Marker, await notInRoom.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);

        // Another room cannot read it by guessing the id either.
        using var otherOwner = api.CreateUser("Grace");
        var otherRoom = await ApiHarness.NewRoomAsync(otherOwner, cancellationToken: Token);
        using var elsewhere = await GetBodyAsync(otherOwner, otherRoom.Code, story.Id);
        Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
    }

    [Fact]
    public async Task A_typed_in_story_an_unknown_story_and_an_unknown_room_have_no_description_to_read()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var owner = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(owner, cancellationToken: Token);
        using var client = api.CreateClientFor(ada);
        using var added = await client.PostAsJsonAsync($"/api/rooms/{ada.Code}/stories", new { title = "Typed in" }, ApiHarness.Json, Token);
        var typed = (await ApiHarness.ReadAsync<StoriesChangedEvent>(added, Token)).Stories[^1];

        using var manual = await GetBodyAsync(client, ada.Code, typed.Id);
        using var unknown = await GetBodyAsync(client, ada.Code, Guid.NewGuid());
        using var noRoom = await GetBodyAsync(client, "ZZZZZZ", typed.Id);

        Assert.Equal(HttpStatusCode.NotFound, manual.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noRoom.StatusCode);
    }

    [Fact]
    public async Task An_issue_with_no_description_and_one_that_disappears_read_as_empty_with_a_new_version()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        var issue = api.GitHub!.AddIssue("app", 12, "Fix", Body);
        api.GitHub.AddIssue("app", 13, "No words", string.Empty);
        var (ada, story) = await AddStoryAsync(api, "fake-org/app#12");
        using var client = api.CreateClientFor(ada);
        using var added = await client.PostAsJsonAsync($"/api/rooms/{ada.Code}/stories/github", new { link = "fake-org/app#13" }, ApiHarness.Json, Token);
        var empty = (await ApiHarness.ReadAsync<StoriesChangedEvent>(added, Token)).Stories[^1];
        Assert.False(empty.HasBody);

        using var none = await GetBodyAsync(client, ada.Code, empty.Id);
        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        Assert.Equal(string.Empty, (await ApiHarness.ReadAsync<StoryBodyResponse>(none, Token)).Html);

        issue.Mode = FakeIssueMode.Gone;
        using var refreshed = await client.PostAsync($"/api/rooms/{ada.Code}/stories/{story.Id}/refresh", content: null, Token);
        Assert.Equal(HttpStatusCode.Gone, refreshed.StatusCode);
        using var gone = await GetBodyAsync(client, ada.Code, story.Id);
        var goneBody = await ApiHarness.ReadAsync<StoryBodyResponse>(gone, Token);
        Assert.Equal(string.Empty, goneBody.Html);
        Assert.Equal(2, goneBody.BodyVersion);
        Assert.Equal("\"2\"", gone.Headers.ETag?.Tag);
    }

    [Fact]
    public async Task A_very_long_description_is_cut_and_says_so()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        var paragraphs = string.Concat(Enumerable.Range(1, 12_000).Select(i => $"<p>Paragraph {i} of a very long description.</p>"));
        api.GitHub!.AddIssue("app", 12, "Long", paragraphs);
        var (ada, story) = await AddStoryAsync(api, "fake-org/app#12");
        using var client = api.CreateClientFor(ada);

        using var response = await GetBodyAsync(client, ada.Code, story.Id);

        var body = await ApiHarness.ReadAsync<StoryBodyResponse>(response, Token);
        Assert.True(body.Truncated);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(body.Html), 1, 256 * 1024);
        Assert.Contains("Paragraph 1 ", body.Html, StringComparison.Ordinal);
        await using var db = api.CreateDbContext();
        Assert.True((await db.Stories.SingleAsync(s => s.Id == story.Id, Token)).BodyTruncated);
    }

    private static async Task<(ParticipantSessionResponse Ada, StoryInfo Story)> AddStoryAsync(ApiHarness api, string link)
    {
        using var owner = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(owner, cancellationToken: Token);
        using var client = api.CreateClientFor(ada);
        using var response = await client.PostAsJsonAsync($"/api/rooms/{ada.Code}/stories/github", new { link }, ApiHarness.Json, Token);
        response.EnsureSuccessStatusCode();
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token);
        return (ada, change.Stories[^1]);
    }

    private static async Task<ParticipantSessionResponse> JoinAsync(ApiHarness api, string code, string name, ParticipantRole role)
    {
        using var client = api.CreateUser(name);
        using var response = await ApiHarness.JoinAsync(client, code, new { displayName = name, role }, Token);
        response.EnsureSuccessStatusCode();
        return await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token);
    }

    private static async Task<HttpResponseMessage> GetBodyAsync(HttpClient client, string code, Guid storyId, string? ifNoneMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{code}/stories/{storyId}/body");
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        return await client.SendAsync(request, Token);
    }
}
