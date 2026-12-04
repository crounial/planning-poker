using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class DeckApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_custom_deck_with_assigned_values_exposes_labels_on_the_board_and_uses_the_values_in_stats()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var ada = await ApiHarness.NewRoomAsync(
            client,
            new
            {
                name = "Sized",
                displayName = "Ada",
                deckKind = "Custom",
                customDeck = new[] { " S = 1 ", "M=2", "L=3", "?" },
            },
            Token);

        var created = await SnapshotAsync(api, ada);
        Assert.Equal(DeckKind.Custom, created.Room.DeckKind);
        Assert.Equal(["S=1", "M=2", "L=3", "?"], created.Room.CustomDeck);
        Assert.Equal(["S", "M", "L", "?"], created.Room.Cards);

        var grace = await JoinAsync(api, ada.Code, "Grace");
        using var adaClient = api.CreateClientFor(ada);
        using var graceClient = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "S", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(graceClient, ada.Code, "L", Token)).EnsureSuccessStatusCode();

        using var unknown = await ApiHarness.VoteAsync(adaClient, ada.Code, "S=1", Token);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        using var reveal = await ApiHarness.RevealAsync(adaClient, ada.Code, Token);
        reveal.EnsureSuccessStatusCode();
        var result = await ApiHarness.ReadAsync<RevealedResult>(reveal, Token);
        Assert.Equal(2, result.Stats.Count);
        Assert.Equal(2, result.Stats.NumericCount);
        Assert.Equal(2m, result.Stats.Average);
        Assert.Equal(2m, result.Stats.Median);
        Assert.Equal(["S", "L"], result.Votes.Select(v => v.Card));

        await using var db = api.CreateDbContext();
        var stored = await db.Votes.AsNoTracking().OrderBy(v => v.CardLabel).ToListAsync(Token);
        Assert.Equal([("L", 3m), ("S", 1m)], stored.Select(v => (v.CardLabel, v.NumericValue!.Value)).ToList());
    }

    [Fact]
    public async Task Duplicate_labels_are_rejected_even_when_the_assigned_values_differ()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        using var create = await ApiHarness.CreateRoomAsync(
            client,
            new { name = "Dup", displayName = "Ada", deckKind = "Custom", customDeck = new[] { "S", "S=1" } },
            Token);
        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);

        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var facilitator = api.CreateClientFor(ada);
        using var change = await ApiHarness.ChangeDeckAsync(
            facilitator, ada.Code, new { deckKind = "Custom", customDeck = new[] { "s=1", "S=2" } }, Token);
        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.Equal(DeckKind.Fibonacci, (await SnapshotAsync(api, ada)).Room.DeckKind);
    }

    [Fact]
    public async Task A_malformed_assigned_value_is_rejected()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        using var response = await ApiHarness.CreateRoomAsync(
            client,
            new { name = "Bad", displayName = "Ada", deckKind = "Custom", customDeck = new[] { "S=1", "M=" } },
            Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Switching_to_tshirt_updates_the_cards_for_everyone_and_a_later_reveal_has_no_average()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        using var facilitator = api.CreateClientFor(ada);

        using var response = await ApiHarness.ChangeDeckAsync(
            facilitator, ada.Code, new { deckKind = "TShirt" }, Token);
        response.EnsureSuccessStatusCode();

        var forGrace = await SnapshotAsync(api, grace);
        Assert.Equal(DeckKind.TShirt, forGrace.Room.DeckKind);
        Assert.Equal(["XS", "S", "M", "L", "XL", "?", "\u2615"], forGrace.Room.Cards);
        Assert.Null(forGrace.Room.CustomDeck);

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "M", Token)).EnsureSuccessStatusCode();
        using var reveal = await ApiHarness.RevealAsync(facilitator, ada.Code, Token);
        var result = await ApiHarness.ReadAsync<RevealedResult>(reveal, Token);
        Assert.Null(result.Stats.Average);
        Assert.Null(result.Stats.Median);
        Assert.Equal(0, result.Stats.NumericCount);
        Assert.Equal("M", result.Votes.Single().Card);
    }

    private static async Task<ParticipantSessionResponse> JoinAsync(
        ApiHarness api,
        string code,
        string name)
    {
        using var client = api.CreateClient();
        using var response = await ApiHarness.JoinAsync(client, code, new { displayName = name }, Token);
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
