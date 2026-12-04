using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

/// <summary>What each role may call: vote, reveal, re-vote, and change the deck.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class RoleAuthorizationTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_voter_may_vote_but_cannot_reveal_revote_or_change_the_deck()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var voter = api.CreateClientFor(grace);

        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();

        using var reveal = await ApiHarness.RevealAsync(voter, ada.Code, Token);
        using var revote = await ApiHarness.RevoteAsync(voter, ada.Code, Token);
        using var deck = await ApiHarness.ChangeDeckAsync(voter, ada.Code, new { deckKind = "TShirt" }, Token);

        Assert.Equal(HttpStatusCode.Forbidden, reveal.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, revote.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deck.StatusCode);
        Assert.Contains("no-store", reveal.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        Assert.Equal(DeckKind.Fibonacci, (await SnapshotAsync(api, ada)).Room.DeckKind);
        Assert.Null((await SnapshotAsync(api, ada)).Result);
    }

    [Fact]
    public async Task An_observer_can_read_the_board_but_cannot_vote_reveal_revote_or_change_the_deck()
    {
        var (api, ada, _, linus) = await OpenAsync();
        await using var _ = api;
        using var observer = api.CreateClientFor(linus);

        var snapshot = await SnapshotAsync(api, linus);
        Assert.Equal(ParticipantRole.Observer, snapshot.You.Role);
        Assert.Equal("Story 1", Assert.Single(snapshot.Stories).Title);
        Assert.NotEmpty(snapshot.Room.Cards);

        using var vote = await ApiHarness.VoteAsync(observer, ada.Code, "5", Token);
        using var reveal = await ApiHarness.RevealAsync(observer, ada.Code, Token);
        using var revote = await ApiHarness.RevoteAsync(observer, ada.Code, Token);
        using var deck = await ApiHarness.ChangeDeckAsync(observer, ada.Code, new { deckKind = "TShirt" }, Token);

        Assert.Equal(HttpStatusCode.Forbidden, vote.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reveal.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, revote.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deck.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Empty(await db.Votes.ToListAsync(Token));
        Assert.Equal(DeckKind.Fibonacci, (await db.Rooms.SingleAsync(r => r.Code == ada.Code, Token)).DeckKind);
    }

    [Fact]
    public async Task The_facilitator_may_vote_reveal_revote_and_change_the_deck()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        (await ApiHarness.ChangeDeckAsync(facilitator, ada.Code, new { deckKind = "TShirt" }, Token))
            .EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "M", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevoteAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();

        var snapshot = await SnapshotAsync(api, ada);
        Assert.Equal(DeckKind.TShirt, snapshot.Room.DeckKind);
        Assert.Equal(["XS", "S", "M", "L", "XL", "?", "\u2615"], snapshot.Room.Cards);
        Assert.Equal(StoryStatus.Voting, Assert.Single(snapshot.Stories).Status);
        Assert.Equal(2, snapshot.Stories[0].CurrentRound);
        Assert.Null(snapshot.Result);
        Assert.Null(snapshot.You.Vote);
    }

    // ---------------------------------------------------------------- re-vote

    [Fact]
    public async Task A_revote_starts_a_new_round_and_keeps_the_previous_votes()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        var first = await SnapshotAsync(api, ada);
        Assert.Equal(1, first.Result!.Round);
        Assert.Equal(2, first.Result.Votes.Count);

        using var response = await ApiHarness.RevoteAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        var reset = await ApiHarness.ReadAsync<RoundReset>(response, Token);
        Assert.Equal(first.CurrentStoryId, reset.StoryId);
        Assert.Equal(2, reset.Round);

        var snapshot = await SnapshotAsync(api, grace);
        var story = Assert.Single(snapshot.Stories);
        Assert.Equal((StoryStatus.Voting, 2), (story.Status, story.CurrentRound));
        Assert.Null(story.FinalEstimate);
        Assert.Null(snapshot.Result);
        Assert.Null(snapshot.You.Vote);
        Assert.All(snapshot.Participants, p => Assert.False(p.HasVoted));

        await using var db = api.CreateDbContext();
        var stored = await db.Votes.AsNoTracking().ToListAsync(Token);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, v => Assert.Equal(1, v.Round));

        (await ApiHarness.VoteAsync(voter, ada.Code, "13", Token)).EnsureSuccessStatusCode();
        var mid = await SnapshotAsync(api, grace);
        Assert.Equal("13", mid.You.Vote);
        Assert.Null(mid.Result);
        Assert.Equal(3, await db.Votes.CountAsync(Token));
        Assert.Equal(2, await db.Votes.CountAsync(v => v.Round == 1, Token));
    }

    [Fact]
    public async Task A_revote_is_refused_until_the_round_has_been_revealed_and_in_a_closed_room()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var early = await ApiHarness.RevoteAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        using var stillHidden = await ApiHarness.RevoteAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, stillHidden.StatusCode);
        Assert.Equal(1, (await SnapshotAsync(api, ada)).Stories.Single().CurrentRound);

        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        await api.CloseRoomAsync(ada.Code, Token);
        using var closed = await ApiHarness.RevoteAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        Assert.Equal(StoryStatus.Revealed, (await SnapshotAsync(api, ada)).Stories.Single().Status);
    }

    // ---------------------------------------------------------------- deck

    [Fact]
    public async Task The_facilitator_can_change_the_deck_before_anyone_votes_or_after_a_revote()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var toShirt = await ApiHarness.ChangeDeckAsync(facilitator, ada.Code, new { deckKind = "TShirt" }, Token);
        Assert.Equal(HttpStatusCode.OK, toShirt.StatusCode);
        var shirt = await ApiHarness.ReadAsync<DeckChangedEvent>(toShirt, Token);
        Assert.Equal(DeckKind.TShirt, shirt.DeckKind);
        Assert.Null(shirt.CustomDeck);
        Assert.Equal(["XS", "S", "M", "L", "XL", "?", "\u2615"], shirt.Cards);
        Assert.Equal(shirt.Cards, (await SnapshotAsync(api, ada)).Room.Cards);

        var customBody = new { deckKind = "Custom", customDeck = new[] { "XS", "M", "XL" } };
        using var toCustom = await ApiHarness.ChangeDeckAsync(facilitator, ada.Code, customBody, Token);
        toCustom.EnsureSuccessStatusCode();
        Assert.Equal(["XS", "M", "XL"], (await SnapshotAsync(api, ada)).Room.Cards);

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "M", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();

        using var whileShowing = await ApiHarness.ChangeDeckAsync(
            facilitator, ada.Code, new { deckKind = "Fibonacci" }, Token);
        Assert.Equal(HttpStatusCode.Conflict, whileShowing.StatusCode);
        Assert.Equal(["XS", "M", "XL"], (await SnapshotAsync(api, ada)).Room.Cards);
        Assert.Equal("M", (await SnapshotAsync(api, ada)).Result!.Votes.Single().Card);

        (await ApiHarness.RevoteAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        using var afterRevote = await ApiHarness.ChangeDeckAsync(
            facilitator, ada.Code, new { deckKind = "Fibonacci" }, Token);
        afterRevote.EnsureSuccessStatusCode();
        var later = await SnapshotAsync(api, ada);
        Assert.Equal(DeckKind.Fibonacci, later.Room.DeckKind);
        Assert.Null(later.Room.CustomDeck);
        Assert.Null(later.Result);
    }

    [Fact]
    public async Task Changing_the_deck_is_blocked_once_someone_has_voted()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();

        using var response = await ApiHarness.ChangeDeckAsync(facilitator, ada.Code, new { deckKind = "TShirt" }, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DeckKind.Fibonacci, (await SnapshotAsync(api, ada)).Room.DeckKind);
        Assert.Equal("5", (await SnapshotAsync(api, grace)).You.Vote);
    }

    [Fact]
    public async Task Changing_the_deck_validates_the_body_like_creating_a_room()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var missing = await ApiHarness.ChangeDeckAsync(facilitator, ada.Code, new { }, Token);
        using var customWithoutCards = await ApiHarness.ChangeDeckAsync(
            facilitator, ada.Code, new { deckKind = "Custom" }, Token);
        using var cardsOnFibonacci = await ApiHarness.ChangeDeckAsync(
            facilitator, ada.Code, new { deckKind = "Fibonacci", customDeck = new[] { "A", "B" } }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, customWithoutCards.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, cardsOnFibonacci.StatusCode);
        Assert.Equal(DeckKind.Fibonacci, (await SnapshotAsync(api, ada)).Room.DeckKind);
    }

    [Fact]
    public async Task Changing_the_deck_is_refused_in_a_closed_room()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        await api.CloseRoomAsync(ada.Code, Token);

        using var response = await ApiHarness.ChangeDeckAsync(facilitator, ada.Code, new { deckKind = "TShirt" }, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Changing_the_deck_needs_a_participant_token()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var anonymous = api.CreateSignedOutClient();

        using var response = await ApiHarness.ChangeDeckAsync(anonymous, ada.Code, new { deckKind = "TShirt" }, Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---------------------------------------------------------------- helpers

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

    private static async Task<RoomSnapshot> SnapshotAsync(ApiHarness api, ParticipantSessionResponse who)
    {
        using var client = api.CreateClientFor(who);
        using var response = await client.GetAsync($"/api/rooms/{who.Code}", Token);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<RoomSnapshot>(
            await response.Content.ReadAsStringAsync(Token), ApiHarness.Json)!;
    }
}
