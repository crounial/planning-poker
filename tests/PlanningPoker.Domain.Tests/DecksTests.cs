using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;

namespace PlanningPoker.Domain.Tests;

public sealed class DecksTests
{
    [Fact]
    public void Fibonacci_deck_is_the_documented_cards_with_numeric_values_for_numbers_only()
    {
        var deck = Decks.For(DeckKind.Fibonacci, customDeckJson: null);

        Assert.Equal(
            ["0", "1", "2", "3", "5", "8", "13", "21", "?", "\u2615"],
            deck.Select(c => c.Label));
        Assert.Equal([0m, 1m, 2m, 3m, 5m, 8m, 13m, 21m], deck.Where(c => c.Value.HasValue).Select(c => c.Value!.Value));
        Assert.All(deck.Where(c => c.Label is "?" or "\u2615"), c => Assert.Null(c.Value));
    }

    [Fact]
    public void TShirt_deck_has_no_numeric_cards()
    {
        var deck = Decks.For(DeckKind.TShirt, customDeckJson: null);

        Assert.Equal(["XS", "S", "M", "L", "XL", "?", "\u2615"], deck.Select(c => c.Label));
        Assert.All(deck, c => Assert.Null(c.Value));
    }

    [Fact]
    public void Custom_deck_reads_the_room_json_and_treats_plain_numbers_as_values()
    {
        var deck = Decks.For(DeckKind.Custom, "[\"1\",\"2.5\",\"Huge\"]");

        Assert.Equal(["1", "2.5", "Huge"], deck.Select(c => c.Label));
        Assert.Equal([1m, 2.5m, null], deck.Select(c => c.Value));
    }

    [Fact]
    public void Deck_comes_from_the_room()
    {
        var room = new Room { DeckKind = DeckKind.Custom, CustomDeckJson = "[\"A\",\"B\"]" };

        Assert.Equal(["A", "B"], Decks.For(room).Select(c => c.Label));
    }

    [Theory]
    [InlineData("5", "5")]
    [InlineData(" 5 ", "5")]
    [InlineData("xl", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Find_matches_a_label_ignoring_case_and_space(string? label, string? expected)
    {
        Assert.Equal(expected, Decks.Find(Decks.Fibonacci, label)?.Label);
    }

    [Fact]
    public void Find_is_case_insensitive_for_letters()
    {
        Assert.Equal("XL", Decks.Find(Decks.TShirt, "xl")?.Label);
    }
}
