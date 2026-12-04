using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

/// <summary>Zero-vote delete, Clear votes, the round clock and vote latency, story counts, paging and subset reorder.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class StoryExtrasApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------- delete

    [Fact]
    public async Task A_story_nobody_voted_on_can_be_deleted_and_the_change_is_pushed()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        var extra = await AddAsync(api, ada, "Extra");
        await using var connection = api.CreateHubConnection(ada.Code, grace, HttpTransportType.LongPolling);
        var got = new TaskCompletionSource<StoriesChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<StoriesChangedEvent>("StoriesChanged", change => got.TrySetResult(change));
        await connection.StartAsync(Token);

        using var response = await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, extra.Id, Token);

        response.EnsureSuccessStatusCode();
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token);
        Assert.Equal(["Story 1"], change.Stories.Select(s => s.Title));
        Assert.Equal(new StoryCounts(1, 0, 1), change.StoryCounts);
        var pushed = await got.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(["Story 1"], pushed.Stories.Select(s => s.Title));
        Assert.Equal(new StoryCounts(1, 0, 1), pushed.StoryCounts);
    }

    [Fact]
    public async Task A_story_with_a_card_in_any_round_cannot_be_deleted()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        var current = (await SnapshotAsync(api, ada)).Stories[0];
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();

        using var hidden = await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, current.Id, Token);
        Assert.Equal(HttpStatusCode.Conflict, hidden.StatusCode);

        // An earlier round's card still counts after a re-vote opens an empty round.
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevoteAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        using var later = await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, current.Id, Token);
        Assert.Equal(HttpStatusCode.Conflict, later.StatusCode);

        var snapshot = await SnapshotAsync(api, ada);
        var kept = Assert.Single(snapshot.Stories);
        Assert.Equal(1, kept.VoteCount);
        Assert.Equal(2, kept.CurrentRound);
    }

    [Fact]
    public async Task Deleting_the_story_on_the_board_moves_to_the_next_pending_one_and_stops_the_timer()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        var second = await AddAsync(api, ada, "Second");
        var first = (await SnapshotAsync(api, ada)).Stories[0];
        (await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 60 }, Token)).EnsureSuccessStatusCode();

        using var response = await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, first.Id, Token);

        response.EnsureSuccessStatusCode();
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token);
        Assert.Equal(second.Id, change.CurrentStoryId);
        var board = Assert.Single(change.Stories);
        Assert.Equal(StoryStatus.Voting, board.Status);
        Assert.NotNull(board.RoundStartedAt);
        var snapshot = await SnapshotAsync(api, ada);
        Assert.Equal(TimerStatus.Idle, snapshot.Timer.Status);
        Assert.Equal(second.Id, snapshot.CurrentStoryId);
    }

    [Fact]
    public async Task Deleting_the_only_story_leaves_the_board_empty_and_new_stories_can_still_be_added()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        var only = (await SnapshotAsync(api, ada)).Stories[0];

        using var response = await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, only.Id, Token);

        response.EnsureSuccessStatusCode();
        var change = await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token);
        Assert.Empty(change.Stories);
        Assert.Null(change.CurrentStoryId);
        Assert.Equal(new StoryCounts(0, 0, 0), change.StoryCounts);
        var added = await AddAsync(api, ada, "Fresh");
        Assert.Equal(StoryStatus.Pending, added.Status);
    }

    [Fact]
    public async Task Delete_needs_the_facilitator_a_real_story_and_an_open_room()
    {
        var (api, ada, grace, linus) = await OpenAsync();
        await using var _ = api;
        var extra = await AddAsync(api, ada, "Extra");
        foreach (var who in new[] { grace, linus })
        {
            using var client = api.CreateClientFor(who);
            using var response = await ApiHarness.DeleteStoryAsync(client, ada.Code, extra.Id, Token);
            using var clear = await ApiHarness.ClearVotesAsync(client, ada.Code, Token);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, clear.StatusCode);
        }

        using var facilitator = api.CreateClientFor(ada);
        using var anonymous = api.CreateSignedOutClient();
        using var missing = await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, Guid.NewGuid(), Token);
        using var unauth = await ApiHarness.DeleteStoryAsync(anonymous, ada.Code, extra.Id, Token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        await api.CloseRoomAsync(ada.Code, Token);
        using var closed = await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, extra.Id, Token);
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
    }

    // ---------------------------------------------------------------------- clear votes

    [Fact]
    public async Task Clear_votes_wipes_the_hidden_cards_keeps_the_round_and_is_pushed()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "3", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        await using var connection = api.CreateHubConnection(ada.Code, grace, HttpTransportType.LongPolling);
        var got = new TaskCompletionSource<RoundReset>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<RoundReset>("RoundReset", reset => got.TrySetResult(reset));
        await connection.StartAsync(Token);
        var story = (await SnapshotAsync(api, ada)).Stories[0];

        using var response = await ApiHarness.ClearVotesAsync(facilitator, ada.Code, Token);

        response.EnsureSuccessStatusCode();
        var reset = await ApiHarness.ReadAsync<RoundReset>(response, Token);
        Assert.Equal((story.Id, 1), (reset.StoryId, reset.Round));
        Assert.NotNull(reset.RoundStartedAt);
        var pushed = await got.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal((story.Id, 1), (pushed.StoryId, pushed.Round));

        var snapshot = await SnapshotAsync(api, grace);
        Assert.All(snapshot.Participants, p => Assert.False(p.HasVoted));
        Assert.Null(snapshot.You.Vote);
        var after = Assert.Single(snapshot.Stories);
        Assert.Equal((StoryStatus.Voting, 1, 0), (after.Status, after.CurrentRound, after.VoteCount));

        // The cleared round is open again, so people can vote and it can be revealed.
        (await ApiHarness.VoteAsync(voter, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        using var reveal = await ApiHarness.RevealAsync(facilitator, ada.Code, Token);
        reveal.EnsureSuccessStatusCode();
        var result = await ApiHarness.ReadAsync<RevealedResult>(reveal, Token);
        Assert.Equal(["8"], result.Votes.Select(v => v.Card));
    }

    [Fact]
    public async Task Clear_votes_is_refused_when_there_is_nothing_to_clear_or_the_cards_are_showing()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);

        using var none = await ApiHarness.ClearVotesAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);

        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        using var revealed = await ApiHarness.ClearVotesAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, revealed.StatusCode);
        Assert.Equal(["5"], (await SnapshotAsync(api, ada)).Result!.Votes.Select(v => v.Card));

        var only = (await SnapshotAsync(api, ada)).Stories[0];
        (await ApiHarness.DeleteStoryAsync(facilitator, ada.Code, only.Id, Token)).Dispose();
        using var empty = await ApiHarness.ClearVotesAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, empty.StatusCode);
    }

    [Fact]
    public async Task Clear_votes_is_refused_in_a_closed_room()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        await api.CloseRoomAsync(ada.Code, Token);

        using var closed = await ApiHarness.ClearVotesAsync(facilitator, ada.Code, Token);

        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
    }

    // ---------------------------------------------------------------------- round clock and latency

    [Fact]
    public async Task Each_vote_reports_how_long_it_took_from_the_start_of_the_round_and_never_which_card()
    {
        var clock = new ManualClock();
        await using var api = await ApiHarness.StartAsync(sql, configure: Use(clock));
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        var opened = clock.GetUtcNow();
        Assert.Equal(opened, Assert.Single((await SnapshotAsync(api, ada)).Stories).RoundStartedAt);
        await using var connection = api.CreateHubConnection(ada.Code, ada, HttpTransportType.LongPolling);
        var casts = new List<VoteCastEvent>();
        connection.On<VoteCastEvent>("VoteCast", cast => { lock (casts) { casts.Add(cast); } });
        await connection.StartAsync(Token);

        clock.Advance(TimeSpan.FromSeconds(7.9));
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        clock.Advance(TimeSpan.FromSeconds(12));
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "8", Token)).EnsureSuccessStatusCode();

        var snapshot = await SnapshotAsync(api, ada);
        Assert.Equal(7, snapshot.Participants.Single(p => p.Id == grace.ParticipantId).VoteLatencySeconds);
        Assert.Equal(19, snapshot.Participants.Single(p => p.Id == ada.ParticipantId).VoteLatencySeconds);

        // Changing a card moves the time with it.
        clock.Advance(TimeSpan.FromSeconds(30));
        (await ApiHarness.VoteAsync(voter, ada.Code, "13", Token)).EnsureSuccessStatusCode();
        Assert.Equal(
            49,
            (await SnapshotAsync(api, ada)).Participants.Single(p => p.Id == grace.ParticipantId).VoteLatencySeconds);

        await Eventually(() => { lock (casts) { return casts.Count == 3; } });
        lock (casts)
        {
            Assert.Equal([7, 19, 49], casts.Select(c => c.VoteLatencySeconds));
        }
    }

    [Fact]
    public async Task A_person_who_has_not_voted_has_no_latency_and_a_revealed_round_keeps_it()
    {
        var clock = new ManualClock();
        await using var api = await ApiHarness.StartAsync(sql, configure: Use(clock));
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var facilitator = api.CreateClientFor(ada);

        var before = await SnapshotAsync(api, ada);
        Assert.Null(Assert.Single(before.Participants).VoteLatencySeconds);

        clock.Advance(TimeSpan.FromSeconds(4));
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();

        var revealed = await SnapshotAsync(api, ada);
        Assert.Equal(4, Assert.Single(revealed.Participants).VoteLatencySeconds);
        Assert.Null(Assert.Single(revealed.Stories).RoundStartedAt);
    }

    [Fact]
    public async Task Re_vote_clear_votes_and_selecting_a_story_restart_the_round_clock()
    {
        var clock = new ManualClock();
        await using var api = await ApiHarness.StartAsync(sql, configure: Use(clock));
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var facilitator = api.CreateClientFor(ada);
        var second = await AddAsync(api, ada, "Second");

        clock.Advance(TimeSpan.FromSeconds(10));
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        using var cleared = await ApiHarness.ClearVotesAsync(facilitator, ada.Code, Token);
        cleared.EnsureSuccessStatusCode();
        var clearedAt = clock.GetUtcNow();
        Assert.Equal(clearedAt, (await ApiHarness.ReadAsync<RoundReset>(cleared, Token)).RoundStartedAt);

        clock.Advance(TimeSpan.FromSeconds(3));
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        Assert.Equal(3, Assert.Single((await SnapshotAsync(api, ada)).Participants).VoteLatencySeconds);

        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        clock.Advance(TimeSpan.FromSeconds(20));
        using var revote = await ApiHarness.RevoteAsync(facilitator, ada.Code, Token);
        revote.EnsureSuccessStatusCode();
        var revoteAt = clock.GetUtcNow();
        Assert.Equal(revoteAt, (await ApiHarness.ReadAsync<RoundReset>(revote, Token)).RoundStartedAt);
        clock.Advance(TimeSpan.FromSeconds(2));
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        Assert.Equal(2, Assert.Single((await SnapshotAsync(api, ada)).Participants).VoteLatencySeconds);

        // Selecting away from a story nobody voted on puts it back to pending, with no round running.
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        clock.Advance(TimeSpan.FromSeconds(5));
        (await ApiHarness.SelectStoryAsync(facilitator, ada.Code, second.Id, Token)).EnsureSuccessStatusCode();
        var picked = clock.GetUtcNow();
        var board = (await SnapshotAsync(api, ada)).Stories.Single(s => s.Id == second.Id);
        Assert.Equal(picked, board.RoundStartedAt);
        var pending = (await SnapshotAsync(api, ada)).Stories;
        Assert.Equal([StoryStatus.Voting], pending.Where(s => s.Id == second.Id).Select(s => s.Status));
    }

    // ---------------------------------------------------------------------- counts and paging

    [Fact]
    public async Task The_snapshot_lists_active_stories_and_counts_every_tab()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        var stories = await SeedAsync(api, ada);

        var snapshot = await SnapshotAsync(api, ada);

        Assert.Equal(new StoryCounts(3, 3, 6), snapshot.StoryCounts);
        Assert.Equal(
            [stories[0].Id, stories[4].Id, stories[5].Id],
            snapshot.Stories.Select(s => s.Id));
    }

    [Fact]
    public async Task Completed_and_all_are_paged_in_display_order()
    {
        var (api, ada, grace, linus) = await OpenAsync();
        await using var _ = api;
        var stories = await SeedAsync(api, ada);

        var completed = await PageAsync(api, ada, "?tab=completed&offset=0&limit=2");
        Assert.Equal([stories[1].Id, stories[2].Id], completed.Items.Select(s => s.Id));
        Assert.Equal((3, 0, 2), (completed.Total, completed.Offset, completed.Limit));
        Assert.Equal(new StoryCounts(3, 3, 6), completed.Counts);
        Assert.All(completed.Items, s => Assert.Equal(StoryStatus.Skipped, s.Status));

        var rest = await PageAsync(api, grace, "?tab=completed&offset=2&limit=2");
        Assert.Equal([stories[3].Id], rest.Items.Select(s => s.Id));

        var all = await PageAsync(api, linus, "?tab=all&offset=4&limit=4");
        Assert.Equal([stories[4].Id, stories[5].Id], all.Items.Select(s => s.Id));
        Assert.Equal(6, all.Total);

        var active = await PageAsync(api, ada, "?tab=active");
        Assert.Equal(3, active.Total);
        Assert.Equal(50, active.Limit);

        var past = await PageAsync(api, ada, "?tab=completed&offset=99&limit=10");
        Assert.Empty(past.Items);
        Assert.Equal(3, past.Total);

        var defaults = await PageAsync(api, ada, "?tab=ALL");
        Assert.Equal(6, defaults.Items.Count);
    }

    [Fact]
    public async Task A_revealed_story_that_is_still_on_the_board_is_active_until_the_board_moves()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();

        var completed = await PageAsync(api, ada, "?tab=completed");
        var active = await PageAsync(api, ada, "?tab=active");

        Assert.Empty(completed.Items);
        var onBoard = Assert.Single(active.Items);
        Assert.Equal((StoryStatus.Revealed, 1), (onBoard.Status, onBoard.VoteCount));
    }

    [Theory]
    [InlineData("?tab=bogus")]
    [InlineData("?tab=7")]
    [InlineData("?offset=-1")]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    public async Task A_bad_page_request_is_refused(string query)
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var client = api.CreateClientFor(ada);

        using var response = await ApiHarness.ListStoriesAsync(client, ada.Code, query, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_page_needs_a_participant_and_is_never_cached()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var anonymous = api.CreateSignedOutClient();
        using var member = api.CreateClientFor(ada);

        using var refused = await ApiHarness.ListStoriesAsync(anonymous, ada.Code, "?tab=all", Token);
        using var ok = await ApiHarness.ListStoriesAsync(member, ada.Code, "?tab=all", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        ok.EnsureSuccessStatusCode();
        Assert.Contains("no-store", ok.Headers.CacheControl?.ToString());
    }

    // ---------------------------------------------------------------------- subset reorder

    [Fact]
    public async Task Reordering_a_subset_reuses_their_places_and_leaves_the_others_alone()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        var stories = await SeedAsync(api, ada);

        // The Completed tab shows stories 2, 3 and 4. Reversing them must not move 1, 5 or 6.
        using var reversed = await ApiHarness.ReorderStoriesAsync(
            facilitator, ada.Code, new { storyIds = new[] { stories[3].Id, stories[2].Id, stories[1].Id } }, Token);

        reversed.EnsureSuccessStatusCode();
        var all = await PageAsync(api, ada, "?tab=all");
        Assert.Equal(
            [stories[0].Id, stories[3].Id, stories[2].Id, stories[1].Id, stories[4].Id, stories[5].Id],
            all.Items.Select(s => s.Id));
        Assert.Equal([1, 2, 3, 4, 5, 6], all.Items.Select(s => s.SortOrder));

        // Stories that are not neighbours swap places.
        using var swapped = await ApiHarness.ReorderStoriesAsync(
            facilitator, ada.Code, new { storyIds = new[] { stories[5].Id, stories[0].Id } }, Token);

        swapped.EnsureSuccessStatusCode();
        var after = await PageAsync(api, ada, "?tab=all");
        Assert.Equal(
            [stories[5].Id, stories[3].Id, stories[2].Id, stories[1].Id, stories[4].Id, stories[0].Id],
            after.Items.Select(s => s.Id));
        var snapshot = await SnapshotAsync(api, ada);
        Assert.Equal(stories[0].Id, snapshot.CurrentStoryId);
    }

    // ---------------------------------------------------------------------- helpers

    /// <summary>Story 1 (on the board) plus five more; stories 2, 3 and 4 are skipped, 5 and 6 are pending.</summary>
    private static async Task<List<StoryInfo>> SeedAsync(ApiHarness api, ParticipantSessionResponse ada)
    {
        using var facilitator = api.CreateClientFor(ada);
        for (var i = 2; i <= 6; i++)
        {
            (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = $"Story {i}" }, Token))
                .EnsureSuccessStatusCode();
        }

        var stories = (await PageAsync(api, ada, "?tab=all")).Items.ToList();
        foreach (var skipped in stories.Skip(1).Take(3))
        {
            (await ApiHarness.SkipStoryAsync(facilitator, ada.Code, skipped.Id, Token)).EnsureSuccessStatusCode();
        }

        return stories;
    }

    private static async Task<StoryInfo> AddAsync(ApiHarness api, ParticipantSessionResponse ada, string title)
    {
        using var facilitator = api.CreateClientFor(ada);
        using var response = await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title }, Token);
        response.EnsureSuccessStatusCode();
        return (await ApiHarness.ReadAsync<StoriesChangedEvent>(response, Token)).Stories.Single(s => s.Title == title);
    }

    private static Action<Microsoft.AspNetCore.Hosting.IWebHostBuilder> Use(TimeProvider clock)
    {
        return builder => builder.ConfigureServices(services => services.AddSingleton(clock));
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25, Token);
        }

        Assert.True(condition());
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

    private static async Task<StoryPage> PageAsync(ApiHarness api, ParticipantSessionResponse who, string query)
    {
        using var client = api.CreateClientFor(who);
        using var response = await ApiHarness.ListStoriesAsync(client, who.Code, query, Token);
        response.EnsureSuccessStatusCode();
        return await ApiHarness.ReadAsync<StoryPage>(response, Token);
    }

    private static async Task<RoomSnapshot> SnapshotAsync(ApiHarness api, ParticipantSessionResponse who)
    {
        using var client = api.CreateClientFor(who);
        using var response = await client.GetAsync($"/api/rooms/{who.Code}", Token);
        response.EnsureSuccessStatusCode();
        return await ApiHarness.ReadAsync<RoomSnapshot>(response, Token);
    }

    /// <summary>A clock the test moves by hand. Timers still run on the real clock.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
