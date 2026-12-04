using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class VotingApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------- the board

    [Fact]
    public async Task A_new_room_has_story_1_open_for_voting_with_the_deck_and_nobody_voted()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        var snapshot = await SnapshotAsync(api, ada);

        var story = Assert.Single(snapshot.Stories);
        Assert.Equal(("Story 1", StoryStatus.Voting, 1), (story.Title, story.Status, story.CurrentRound));
        Assert.Equal(story.Id, snapshot.CurrentStoryId);
        Assert.Equal(["0", "1", "2", "3", "5", "8", "13", "21", "?", "\u2615"], snapshot.Room.Cards);
        Assert.Null(snapshot.You.Vote);
        Assert.All(snapshot.Participants, p => Assert.False(p.HasVoted));
        Assert.Null(snapshot.Result);
    }

    // --------------------------------------------------------------- casting

    [Fact]
    public async Task Voting_returns_204_and_shows_only_that_you_voted_to_everyone_else()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");

        using var adaClient = api.CreateClientFor(ada);
        using var response = await ApiHarness.VoteAsync(adaClient, ada.Code, "5", Token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.Ordinal);

        var mine = await SnapshotAsync(api, ada);
        Assert.Equal("5", mine.You.Vote);
        Assert.True(mine.Participants.Single(p => p.Id == ada.ParticipantId).HasVoted);

        var theirs = await SnapshotAsync(api, grace);
        Assert.Null(theirs.You.Vote);
        Assert.True(theirs.Participants.Single(p => p.Id == ada.ParticipantId).HasVoted);
        Assert.False(theirs.Participants.Single(p => p.Id == grace.ParticipantId).HasVoted);
        Assert.Null(theirs.Result);
    }

    [Fact]
    public async Task A_hidden_card_never_appears_in_anyone_elses_payload()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        // Unusual labels so a leak cannot hide among other numbers. The labels are in the deck listing, which is
        // public, so what must not change is how often they appear once someone has voted.
        var ada = await ApiHarness.NewRoomAsync(
            client,
            new { name = "Hidden", deckKind = "Custom", customDeck = new[] { "Xyzzy", "Plugh" } },
            Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        var before = await RawSnapshotAsync(api, grace);

        using var adaClient = api.CreateClientFor(ada);
        using var voted = await ApiHarness.VoteAsync(adaClient, ada.Code, "Xyzzy", Token);
        voted.EnsureSuccessStatusCode();
        var after = await RawSnapshotAsync(api, grace);

        Assert.Equal(CountOf(before, "Xyzzy"), CountOf(after, "Xyzzy"));
        using var json = JsonDocument.Parse(after);
        foreach (var participant in json.RootElement.GetProperty("participants").EnumerateArray())
        {
            Assert.Equal(
                ["avatarUrl", "displayName", "hasVoted", "id", "isConnected", "joinedAt", "login", "role", "voteLatencySeconds"],
                participant.EnumerateObject().Select(o => o.Name).Order(StringComparer.Ordinal));
        }

        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("result").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("you").GetProperty("vote").ValueKind);
    }

    [Fact]
    public async Task Voting_again_replaces_the_card_and_stores_the_number()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var adaClient = api.CreateClientFor(ada);

        (await ApiHarness.VoteAsync(adaClient, ada.Code, "3", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "13", Token)).EnsureSuccessStatusCode();

        await using var db = api.CreateDbContext();
        var vote = await db.Votes.SingleAsync(Token);
        Assert.Equal(("13", 13m, 1), (vote.CardLabel, vote.NumericValue, vote.Round));
        Assert.Equal("13", (await SnapshotAsync(api, ada)).You.Vote);
    }

    [Fact]
    public async Task A_non_numeric_card_is_stored_without_a_number()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var adaClient = api.CreateClientFor(ada);

        (await ApiHarness.VoteAsync(adaClient, ada.Code, "?", Token)).EnsureSuccessStatusCode();

        await using var db = api.CreateDbContext();
        var vote = await db.Votes.SingleAsync(Token);
        Assert.Equal("?", vote.CardLabel);
        Assert.Null(vote.NumericValue);
    }

    [Fact]
    public async Task Card_labels_match_ignoring_case_and_are_stored_as_the_deck_spells_them()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(
            client, new { name = "Shirts", displayName = "Ada", deckKind = "TShirt" }, Token);
        using var adaClient = api.CreateClientFor(ada);

        using var response = await ApiHarness.VoteAsync(adaClient, ada.Code, " xl ", Token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal("XL", (await db.Votes.SingleAsync(Token)).CardLabel);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("XL")]
    [InlineData("five")]
    public async Task A_card_outside_the_deck_is_rejected_with_400(string card)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var adaClient = api.CreateClientFor(ada);

        using var response = await ApiHarness.VoteAsync(adaClient, ada.Code, card, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Card", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        await using var db = api.CreateDbContext();
        Assert.Empty(await db.Votes.ToListAsync(Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_missing_card_is_rejected_with_400(string? card)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var adaClient = api.CreateClientFor(ada);

        using var response = await ApiHarness.VoteAsync(adaClient, ada.Code, card, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_observer_cannot_vote()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace", ParticipantRole.Observer);
        using var graceClient = api.CreateClientFor(grace);

        using var response = await ApiHarness.VoteAsync(graceClient, ada.Code, "5", Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Empty(await db.Votes.ToListAsync(Token));
    }

    [Fact]
    public async Task Voting_needs_a_participant_token_and_a_real_room()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        using var signedOut = api.CreateSignedOutClient();
        using var anonymous = await ApiHarness.VoteAsync(signedOut, ada.Code, "5", Token);
        using var adaClient = api.CreateClientFor(ada);
        using var unknownRoom = await ApiHarness.VoteAsync(adaClient, "ZZZZZZ", "5", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownRoom.StatusCode);
    }

    [Fact]
    public async Task A_participant_of_another_room_cannot_vote_here()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var otherClient = api.CreateUser("Grace");
        await ApiHarness.NewRoomAsync(otherClient, cancellationToken: Token);

        using var response = await ApiHarness.VoteAsync(otherClient, ada.Code, "5", Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Votes_and_reveals_are_refused_in_a_closed_room()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var adaClient = api.CreateClientFor(ada);
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        await api.CloseRoomAsync(ada.Code, Token);

        using var vote = await ApiHarness.VoteAsync(adaClient, ada.Code, "8", Token);
        using var reveal = await ApiHarness.RevealAsync(adaClient, ada.Code, Token);

        Assert.Equal(HttpStatusCode.Conflict, vote.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, reveal.StatusCode);
    }

    // ---------------------------------------------------------------- reveal

    [Fact]
    public async Task Only_the_facilitator_can_reveal()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        using var graceClient = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(graceClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();

        using var response = await ApiHarness.RevealAsync(graceClient, ada.Code, Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null((await SnapshotAsync(api, ada)).Result);
        await using var db = api.CreateDbContext();
        Assert.Equal(StoryStatus.Voting, (await db.Stories.SingleAsync(Token)).Status);
    }

    [Fact]
    public async Task Revealing_with_no_votes_is_refused()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var adaClient = api.CreateClientFor(ada);

        using var response = await ApiHarness.RevealAsync(adaClient, ada.Code, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(StoryStatus.Voting, (await db.Stories.SingleAsync(Token)).Status);
    }

    [Fact]
    public async Task Reveal_returns_every_card_with_average_median_and_distribution()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        var linus = await JoinAsync(api, ada.Code, "Linus");
        await VoteAllAsync(api, ada.Code, (ada, "3"), (grace, "5"), (linus, "8"));
        using var adaClient = api.CreateClientFor(ada);

        using var response = await ApiHarness.RevealAsync(adaClient, ada.Code, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await ApiHarness.ReadAsync<RevealedResult>(response, Token);
        Assert.Equal(
            [("Ada", "3"), ("Grace", "5"), ("Linus", "8")],
            result.Votes.Select(v => (v.DisplayName, v.Card)).OrderBy(v => v.DisplayName, StringComparer.Ordinal));
        Assert.Equal(3, result.Stats.Count);
        Assert.Equal(5.33m, result.Stats.Average);
        Assert.Equal(5m, result.Stats.Median);
        Assert.Equal(Consensus.None, result.Stats.Consensus);
        Assert.Equal([new CardCount("3", 1), new CardCount("5", 1), new CardCount("8", 1)], result.Stats.Distribution);
        Assert.Null(result.FinalEstimate);
    }

    [Fact]
    public async Task Everyone_sees_the_same_result_after_the_reveal_including_late_openers()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await VoteAllAsync(api, ada.Code, (ada, "5"), (grace, "8"));
        using var adaClient = api.CreateClientFor(ada);
        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();

        var forAda = await SnapshotAsync(api, ada);
        var forGrace = await SnapshotAsync(api, grace);

        Assert.NotNull(forGrace.Result);
        Assert.Equal(forAda.Result!.Votes.Select(v => (v.DisplayName, v.Card)), forGrace.Result.Votes.Select(v => (v.DisplayName, v.Card)));
        Assert.Equal(StoryStatus.Revealed, forGrace.Stories.Single().Status);
        Assert.Equal(Consensus.Near, forGrace.Result.Stats.Consensus);
        Assert.Equal(["5", "8"], forGrace.Result.Stats.NearCards);
        Assert.Equal("8", forGrace.You.Vote);
    }

    [Fact]
    public async Task A_unanimous_numeric_card_is_stored_as_the_stories_estimate()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await VoteAllAsync(api, ada.Code, (ada, "5"), (grace, "5"));
        using var adaClient = api.CreateClientFor(ada);

        using var response = await ApiHarness.RevealAsync(adaClient, ada.Code, Token);

        var result = await ApiHarness.ReadAsync<RevealedResult>(response, Token);
        Assert.Equal(Consensus.Full, result.Stats.Consensus);
        Assert.Equal("5", result.FinalEstimate);
        await using var db = api.CreateDbContext();
        var story = await db.Stories.SingleAsync(Token);
        Assert.Equal(StoryStatus.Revealed, story.Status);
        Assert.Equal("5", story.FinalEstimate);
        Assert.NotNull(story.EstimatedAt);
    }

    [Theory]
    [InlineData("?", "?")] // everyone unsure is a consensus, but not an estimate
    [InlineData("3", "5")]
    public async Task Without_an_agreed_number_the_stories_estimate_stays_empty(string a, string b)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await VoteAllAsync(api, ada.Code, (ada, a), (grace, b));
        using var adaClient = api.CreateClientFor(ada);

        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();

        await using var db = api.CreateDbContext();
        var story = await db.Stories.SingleAsync(Token);
        Assert.Equal(StoryStatus.Revealed, story.Status);
        Assert.Null(story.FinalEstimate);
    }

    [Fact]
    public async Task A_deck_without_numbers_reveals_without_an_average()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(
            client, new { name = "Shirts", displayName = "Ada", deckKind = "TShirt" }, Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await VoteAllAsync(api, ada.Code, (ada, "M"), (grace, "M"));
        using var adaClient = api.CreateClientFor(ada);

        using var response = await ApiHarness.RevealAsync(adaClient, ada.Code, Token);

        var result = await ApiHarness.ReadAsync<RevealedResult>(response, Token);
        Assert.Null(result.Stats.Average);
        Assert.Null(result.Stats.Median);
        Assert.Equal(Consensus.Full, result.Stats.Consensus);
        Assert.Null(result.FinalEstimate);
    }

    [Fact]
    public async Task Revealing_twice_and_voting_after_the_reveal_are_both_refused_and_change_nothing()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await VoteAllAsync(api, ada.Code, (ada, "5"));
        using var adaClient = api.CreateClientFor(ada);
        using var graceClient = api.CreateClientFor(grace);
        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();

        using var again = await ApiHarness.RevealAsync(adaClient, ada.Code, Token);
        using var late = await ApiHarness.VoteAsync(graceClient, ada.Code, "13", Token);
        using var change = await ApiHarness.VoteAsync(adaClient, ada.Code, "21", Token);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, change.StatusCode);
        var result = (await SnapshotAsync(api, grace)).Result!;
        Assert.Equal([("Ada", "5")], result.Votes.Select(v => (v.DisplayName, v.Card)));
    }

    // ------------------------------------------------ persistence and races

    [Fact]
    public async Task Votes_and_the_revealed_result_survive_a_restart()
    {
        await using var first = await ApiHarness.StartAsync(sql);
        using var client = first.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(first, ada.Code, "Grace");
        await VoteAllAsync(first, ada.Code, (ada, "5"), (grace, "5"));
        using var adaClient = first.CreateClientFor(ada);
        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();

        await using var second = ApiHarness.StartOn(first.ConnectionString);
        var snapshot = await SnapshotAsync(second, grace);

        Assert.Equal(StoryStatus.Revealed, snapshot.Stories.Single().Status);
        Assert.Equal("5", snapshot.Stories.Single().FinalEstimate);
        Assert.Equal(2, snapshot.Result!.Votes.Count);
        Assert.Equal("5", snapshot.You.Vote);
    }

    [Fact]
    public async Task A_vote_racing_the_reveal_is_either_in_the_result_or_refused_never_added_afterwards()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var voters = new List<ParticipantSessionResponse>();
        for (var i = 0; i < 8; i++)
        {
            voters.Add(await JoinAsync(api, ada.Code, $"Voter{i}"));
        }

        using var adaClient = api.CreateClientFor(ada);
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        var clients = voters.Select(api.CreateClientFor).ToList();
        try
        {
            var votes = clients.Select(c => ApiHarness.VoteAsync(c, ada.Code, "8", Token)).ToList();
            var reveal = ApiHarness.RevealAsync(adaClient, ada.Code, Token);
            await Task.WhenAll([.. votes, reveal]);

            using var revealResponse = await reveal;
            Assert.Equal(HttpStatusCode.OK, revealResponse.StatusCode);
            var result = await ApiHarness.ReadAsync<RevealedResult>(revealResponse, Token);

            var accepted = 0;
            foreach (var pending in votes)
            {
                using var response = await pending;
                Assert.True(response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Conflict, response.StatusCode.ToString());
                accepted += response.StatusCode == HttpStatusCode.NoContent ? 1 : 0;
            }

            await using var db = api.CreateDbContext();
            var stored = await db.Votes.CountAsync(Token);
            Assert.Equal(accepted + 1, stored);
            Assert.Equal(stored, result.Votes.Count);
            Assert.Equal(stored, (await SnapshotAsync(api, ada)).Result!.Votes.Count);
        }
        finally
        {
            clients.ForEach(c => c.Dispose());
        }
    }

    // -------------------------------------------------------------- helpers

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

    private static async Task VoteAllAsync(
        ApiHarness api,
        string code,
        params (ParticipantSessionResponse Who, string Card)[] votes)
    {
        foreach (var (who, card) in votes)
        {
            using var client = api.CreateClientFor(who);
            using var response = await ApiHarness.VoteAsync(client, code, card, Token);
            response.EnsureSuccessStatusCode();
        }
    }

    private static async Task<string> RawSnapshotAsync(ApiHarness api, ParticipantSessionResponse who)
    {
        using var client = api.CreateClientFor(who);
        using var response = await client.GetAsync($"/api/rooms/{who.Code}", Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(Token);
    }

    private static async Task<RoomSnapshot> SnapshotAsync(ApiHarness api, ParticipantSessionResponse who)
    {
        return JsonSerializer.Deserialize<RoomSnapshot>(await RawSnapshotAsync(api, who), ApiHarness.Json)!;
    }

    private static int CountOf(string text, string needle) =>
        text.Split(needle, StringSplitOptions.None).Length - 1;
}
