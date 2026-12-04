using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class StoryApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_room_starts_with_story_1_selected_and_open_for_voting()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;

        var snapshot = await SnapshotAsync(api, ada);
        var story = Assert.Single(snapshot.Stories);
        Assert.Equal("Story 1", story.Title);
        Assert.Null(story.Description);
        Assert.Equal(StoryStatus.Voting, story.Status);
        Assert.Equal(1, story.SortOrder);
        Assert.Equal(story.Id, snapshot.CurrentStoryId);
        Assert.Null(snapshot.Result);
    }

    [Fact]
    public async Task The_facilitator_can_add_edit_and_reorder_stories_without_changing_the_current_one()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var added = await ApiHarness.AddStoryAsync(
            facilitator, ada.Code, new { title = "  Login page  ", description = "OAuth" }, Token);
        added.EnsureSuccessStatusCode();
        var afterAdd = await ApiHarness.ReadAsync<StoriesChangedEvent>(added, Token);
        Assert.Equal(["Story 1", "Login page"], afterAdd.Stories.Select(s => s.Title));
        Assert.Equal(StoryStatus.Pending, afterAdd.Stories[1].Status);
        Assert.Equal("OAuth", afterAdd.Stories[1].Description);
        Assert.Equal(afterAdd.Stories[0].Id, afterAdd.CurrentStoryId);

        var login = afterAdd.Stories[1];
        using var edited = await ApiHarness.EditStoryAsync(
            facilitator, ada.Code, login.Id, new { title = "Sign in", description = "Microsoft account" }, Token);
        edited.EnsureSuccessStatusCode();
        Assert.Equal("Sign in", (await ApiHarness.ReadAsync<StoriesChangedEvent>(edited, Token)).Stories[1].Title);

        var ids = (await SnapshotAsync(api, ada)).Stories.Select(s => s.Id).Reverse().ToArray();
        using var reordered = await ApiHarness.ReorderStoriesAsync(
            facilitator, ada.Code, new { storyIds = ids }, Token);
        reordered.EnsureSuccessStatusCode();
        var snapshot = await SnapshotAsync(api, grace);
        Assert.Equal(["Sign in", "Story 1"], snapshot.Stories.Select(s => s.Title));
        Assert.Equal([1, 2], snapshot.Stories.Select(s => s.SortOrder));
        Assert.Equal(snapshot.Stories[1].Id, snapshot.CurrentStoryId);
    }

    [Fact]
    public async Task Reorder_rejects_an_empty_repeated_or_unknown_list()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Two" }, Token)).EnsureSuccessStatusCode();
        var first = Assert.Single((await SnapshotAsync(api, ada)).Stories.Take(1)).Id;

        using var empty = await ApiHarness.ReorderStoriesAsync(
            facilitator, ada.Code, new { storyIds = Array.Empty<Guid>() }, Token);
        using var repeated = await ApiHarness.ReorderStoriesAsync(
            facilitator, ada.Code, new { storyIds = new[] { first, first } }, Token);
        using var unknown = await ApiHarness.ReorderStoriesAsync(
            facilitator, ada.Code, new { storyIds = new[] { first, Guid.NewGuid() } }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task Add_and_edit_validate_the_title()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        var storyId = (await SnapshotAsync(api, ada)).Stories[0].Id;

        using var empty = await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "   " }, Token);
        using var tooLong = await ApiHarness.EditStoryAsync(
            facilitator, ada.Code, storyId, new { title = new string('x', 201) }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal("Story 1", (await SnapshotAsync(api, ada)).Stories[0].Title);
    }

    [Fact]
    public async Task Selecting_the_next_story_after_a_reveal_keeps_the_estimate_and_moves_the_board()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);

        (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Login" }, Token))
            .EnsureSuccessStatusCode();
        var start = await SnapshotAsync(api, ada);
        var first = start.Stories[0];
        var second = start.Stories[1];

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();

        using var midVote = await ApiHarness.SelectStoryAsync(facilitator, ada.Code, second.Id, Token);
        // The reveal has finished, so this is allowed.
        midVote.EnsureSuccessStatusCode();
        var moved = await ApiHarness.ReadAsync<StoriesChangedEvent>(midVote, Token);
        Assert.Equal(second.Id, moved.CurrentStoryId);
        Assert.Null(moved.Result);
        // The finished story leaves the Active list; it is on the Completed tab with its estimate.
        var movedStory = Assert.Single(moved.Stories);
        Assert.Equal(second.Id, movedStory.Id);
        Assert.Equal(StoryStatus.Voting, movedStory.Status);
        Assert.Equal(new StoryCounts(1, 1, 2), moved.StoryCounts);
        var completed = Assert.Single((await PageAsync(api, ada, "completed")).Items);
        Assert.Equal(first.Id, completed.Id);
        Assert.Equal(StoryStatus.Revealed, completed.Status);
        Assert.Equal("5", completed.FinalEstimate);

        var graceView = await SnapshotAsync(api, grace);
        Assert.Equal(second.Id, graceView.CurrentStoryId);
        Assert.Null(graceView.Result);
        Assert.Null(graceView.You.Vote);
        Assert.All(graceView.Participants, p => Assert.False(p.HasVoted));
        Assert.Equal("5", Assert.Single((await PageAsync(api, grace, "completed")).Items).FinalEstimate);

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        var done = await SnapshotAsync(api, ada);
        var everything = (await PageAsync(api, ada, "all")).Items;
        Assert.Equal(["5", "8"], everything.Select(s => s.FinalEstimate));
        Assert.Equal("8", Assert.Single(done.Stories).FinalEstimate);
        Assert.Equal(second.Id, done.CurrentStoryId);
        Assert.Equal("8", done.Result!.FinalEstimate);
    }

    [Fact]
    public async Task Selecting_another_story_is_blocked_once_anyone_has_voted()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Next" }, Token))
            .EnsureSuccessStatusCode();
        var next = (await SnapshotAsync(api, ada)).Stories[1];
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "3", Token)).EnsureSuccessStatusCode();

        using var response = await ApiHarness.SelectStoryAsync(facilitator, ada.Code, next.Id, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal((await SnapshotAsync(api, ada)).Stories[0].Id, (await SnapshotAsync(api, ada)).CurrentStoryId);
    }

    [Fact]
    public async Task Selecting_a_revealed_story_shows_its_result_again_and_keeps_the_estimate()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Next" }, Token))
            .EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        var stories = (await SnapshotAsync(api, ada)).Stories;
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, stories[1].Id, Token)).EnsureSuccessStatusCode();

        using var back = await ApiHarness.SelectStoryAsync(facilitator, ada.Code, stories[0].Id, Token);
        back.EnsureSuccessStatusCode();
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(back, Token);
        Assert.Equal(stories[0].Id, change.CurrentStoryId);
        Assert.Equal(StoryStatus.Revealed, change.Stories[0].Status);
        Assert.Equal("5", change.Stories[0].FinalEstimate);
        Assert.Equal(StoryStatus.Pending, change.Stories[1].Status);
        Assert.NotNull(change.Result);
        Assert.Equal(stories[0].Id, change.Result!.StoryId);
        Assert.Equal("5", change.Result.FinalEstimate);
    }

    [Fact]
    public async Task Skipping_the_current_story_moves_to_the_next_pending_one()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Later" }, Token))
            .EnsureSuccessStatusCode();
        var start = await SnapshotAsync(api, ada);
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "2", Token)).EnsureSuccessStatusCode();

        using var skipped = await ApiHarness.SkipStoryAsync(facilitator, ada.Code, start.Stories[0].Id, Token);
        skipped.EnsureSuccessStatusCode();
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(skipped, Token);
        var skippedStory = Assert.Single((await PageAsync(api, ada, "completed")).Items);
        Assert.Equal(start.Stories[0].Id, skippedStory.Id);
        Assert.Equal(StoryStatus.Skipped, skippedStory.Status);
        Assert.Null(skippedStory.FinalEstimate);
        Assert.Equal(start.Stories[1].Id, change.CurrentStoryId);
        var board = Assert.Single(change.Stories);
        Assert.Equal(start.Stories[1].Id, board.Id);
        Assert.Equal(StoryStatus.Voting, board.Status);
        Assert.Null(change.Result);
    }

    [Fact]
    public async Task A_revealed_story_cannot_be_skipped()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        var storyId = (await SnapshotAsync(api, ada)).Stories[0].Id;

        using var response = await ApiHarness.SkipStoryAsync(facilitator, ada.Code, storyId, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("5", (await SnapshotAsync(api, ada)).Stories[0].FinalEstimate);
    }

    [Fact]
    public async Task A_voter_or_observer_cannot_manage_stories_and_a_closed_room_refuses_changes()
    {
        var (api, ada, grace, linus) = await OpenAsync();
        await using var _ = api;
        var storyId = (await SnapshotAsync(api, ada)).Stories[0].Id;

        foreach (var who in new[] { grace, linus })
        {
            using var client = api.CreateClientFor(who);
            using var add = await ApiHarness.AddStoryAsync(client, ada.Code, new { title = "Nope" }, Token);
            using var edit = await ApiHarness.EditStoryAsync(client, ada.Code, storyId, new { title = "Nope" }, Token);
            using var select = await ApiHarness.SelectStoryAsync(client, ada.Code, storyId, Token);
            using var skip = await ApiHarness.SkipStoryAsync(client, ada.Code, storyId, Token);
            Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, select.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, skip.StatusCode);
        }

        using var facilitator = api.CreateClientFor(ada);
        await api.CloseRoomAsync(ada.Code, Token);
        using var closed = await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Too late" }, Token);
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
    }

    [Fact]
    public async Task Adding_a_story_is_pushed_to_everyone_in_the_room()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        await using var connection = api.CreateHubConnection(ada.Code, grace, HttpTransportType.LongPolling);
        var got = new TaskCompletionSource<StoriesChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<StoriesChangedEvent>("StoriesChanged", change => got.TrySetResult(change));
        await connection.StartAsync(Token);
        using var facilitator = api.CreateClientFor(ada);

        (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Pushed" }, Token))
            .EnsureSuccessStatusCode();

        var change = await got.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(["Story 1", "Pushed"], change.Stories.Select(s => s.Title));
        Assert.Equal(change.Stories[0].Id, change.CurrentStoryId);
    }

    [Fact]
    public async Task Story_commands_need_a_participant_token_and_a_real_story()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var anonymous = api.CreateSignedOutClient();
        using var facilitator = api.CreateClientFor(ada);

        using var unauth = await ApiHarness.AddStoryAsync(anonymous, ada.Code, new { title = "X" }, Token);
        using var missing = await ApiHarness.SelectStoryAsync(facilitator, ada.Code, Guid.NewGuid(), Token);

        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private async Task<(
        ApiHarness Api,
        ParticipantSessionResponse Ada,
        ParticipantSessionResponse Grace,
        ParticipantSessionResponse Linus)> OpenAsync()
    {
        var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        var linus = await JoinAsync(api, ada.Code, "Linus", ParticipantRole.Observer);
        return (api, ada, grace, linus);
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

    private static async Task<StoryPage> PageAsync(
        ApiHarness api, ParticipantSessionResponse who, string tab, int offset = 0, int limit = 50)
    {
        using var client = api.CreateClientFor(who);
        using var response = await ApiHarness.ListStoriesAsync(
            client, who.Code, $"?tab={tab}&offset={offset}&limit={limit}", Token);
        response.EnsureSuccessStatusCode();
        return await ApiHarness.ReadAsync<StoryPage>(response, Token);
    }

    private static async Task<RoomSnapshot> SnapshotAsync(ApiHarness api, ParticipantSessionResponse who)
    {
        using var client = api.CreateClientFor(who);
        using var response = await client.GetAsync($"/api/rooms/{who.Code}", Token);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<RoomSnapshot>(
            await response.Content.ReadAsStringAsync(Token), ApiHarness.Json)!;
    }
}
