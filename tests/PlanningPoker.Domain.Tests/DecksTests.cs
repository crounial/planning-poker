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

    public static TheoryData<string, string, string?, string> CustomCardCases() =>
    [
        ("S", "S", null, "S"),
        (" 2.5 ", "2.5", "2.5", "2.5"),
        ("S=1", "S", "1", "S=1"),
        (" S = 2.5 ", "S", "2.5", "S=2.5"),
        ("Huge=13", "Huge", "13", "Huge=13"),
        ("8=8", "8", "8", "8"),
        ("?", "?", null, "?"),
    ];

    [Theory]
    [MemberData(nameof(CustomCardCases))]
    public void A_custom_card_can_be_a_label_a_number_or_a_label_with_a_value(
        string raw, string label, string? value, string stored)
    {
        Assert.True(Decks.TryParse(raw, out var card, out var written, out var error), error);
        Assert.Null(error);
        Assert.Equal(label, card.Label);
        Assert.Equal(value is null ? null : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), card.Value);
        Assert.Equal(stored, written);
        Assert.Equal(written, Decks.Format(card));
    }

    [Theory]
    [InlineData("S=")]
    [InlineData("=1")]
    [InlineData("S=nope")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_malformed_custom_card_is_rejected(string raw)
    {
        Assert.False(Decks.TryParse(raw, out _, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Custom_deck_reads_assigned_values_and_plain_numbers()
    {
        var deck = Decks.For(DeckKind.Custom, """["S=1","M=2","L=3","?","2.5"]""");

        Assert.Equal(["S", "M", "L", "?", "2.5"], deck.Select(c => c.Label));
        Assert.Equal([1m, 2m, 3m, null, 2.5m], deck.Select(c => c.Value));
        Assert.Equal("S", Decks.Find(deck, "s")?.Label);
        Assert.Null(Decks.Find(deck, "S=1"));
    }
}
