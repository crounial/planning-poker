using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;

namespace PlanningPoker.Domain.Tests;

public sealed class VoteStatsTests
{
    private static VoteStats Fib(params string[] votes) => VoteStats.Compute(Decks.Fibonacci, votes);

    [Fact]
    public void No_votes_gives_empty_stats()
    {
        var stats = Fib();

        Assert.Equal(0, stats.Count);
        Assert.Empty(stats.Distribution);
        Assert.Null(stats.Average);
        Assert.Null(stats.Median);
        Assert.Equal(Consensus.None, stats.Consensus);
    }

    [Fact]
    public void Average_and_median_use_only_numeric_cards()
    {
        var stats = Fib("3", "5", "8", "?", "\u2615");

        Assert.Equal(5, stats.Count);
        Assert.Equal(3, stats.NumericCount);
        Assert.Equal(5.33m, stats.Average);
        Assert.Equal(5m, stats.Median);
    }

    [Theory]
    [InlineData(new[] { "1", "2" }, 1.5)]
    [InlineData(new[] { "1", "2", "3", "21" }, 2.5)]
    [InlineData(new[] { "8" }, 8)]
    [InlineData(new[] { "0", "0", "13" }, 0)]
    public void Median_is_the_middle_value_or_the_mean_of_the_two_middle_values(string[] votes, double expected)
    {
        Assert.Equal((decimal)expected, Fib(votes).Median);
    }

    [Fact]
    public void Average_is_rounded_to_two_places_away_from_zero()
    {
        // 1 + 2 + 2 = 5 / 3 = 1.666...
        Assert.Equal(1.67m, Fib("1", "2", "2").Average);
        // (0 + 1 + 1 + 1 + 1 + 1 + 1 + 1) ... exact halves round up: (1 + 2) / 2 = 1.5 stays 1.5
        Assert.Equal(1.5m, Fib("1", "2").Average);
    }

    [Fact]
    public void Only_non_numeric_votes_have_no_average_or_median()
    {
        var stats = Fib("?", "\u2615", "?");

        Assert.Equal(3, stats.Count);
        Assert.Equal(0, stats.NumericCount);
        Assert.Null(stats.Average);
        Assert.Null(stats.Median);
    }

    [Fact]
    public void Distribution_is_in_deck_order_and_leaves_out_unused_cards()
    {
        var stats = Fib("13", "3", "?", "3", "13", "13");

        Assert.Equal(
            [new CardCount("3", 2), new CardCount("13", 3), new CardCount("?", 1)],
            stats.Distribution);
    }

    [Fact]
    public void Matching_a_card_ignores_case_and_surrounding_space()
    {
        var stats = VoteStats.Compute(Decks.TShirt, ["xl", " XL "]);

        Assert.Equal([new CardCount("XL", 2)], stats.Distribution);
    }

    [Fact]
    public void A_card_that_is_not_in_the_deck_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => Fib("4"));
    }

    // -------------------------------------------------------------- consensus

    [Fact]
    public void Everyone_choosing_the_same_card_is_full_consensus()
    {
        var stats = Fib("5", "5", "5");

        Assert.Equal(Consensus.Full, stats.Consensus);
        Assert.Equal("5", stats.ConsensusCard);
        Assert.Empty(stats.NearCards);
    }

    [Fact]
    public void A_single_vote_is_not_a_consensus()
    {
        Assert.Equal(Consensus.None, Fib("5").Consensus);
    }

    [Fact]
    public void Full_consensus_also_applies_to_non_numeric_cards()
    {
        var stats = VoteStats.Compute(Decks.TShirt, ["M", "M"]);

        Assert.Equal(Consensus.Full, stats.Consensus);
        Assert.Equal("M", stats.ConsensusCard);
        Assert.Null(stats.Average);
    }

    [Theory]
    [InlineData("5", "8")]
    [InlineData("0", "1")]
    [InlineData("13", "21")]
    public void Two_neighbouring_numeric_cards_are_near_consensus(string a, string b)
    {
        var stats = Fib(a, b, a, b);

        Assert.Equal(Consensus.Near, stats.Consensus);
        Assert.Null(stats.ConsensusCard);
        Assert.Equal(2, stats.NearCards.Count);
        Assert.Contains(a, stats.NearCards);
        Assert.Contains(b, stats.NearCards);
    }

    [Fact]
    public void Near_consensus_lists_the_cards_in_deck_order()
    {
        Assert.Equal(["5", "8"], Fib("8", "5").NearCards);
    }

    [Theory]
    [InlineData("5", "13")] // one card apart in the deck (8 is between them)
    [InlineData("1", "3")]
    public void Cards_further_apart_than_one_step_are_not_near(string a, string b)
    {
        Assert.Equal(Consensus.None, Fib(a, b).Consensus);
    }

    [Fact]
    public void Three_different_cards_are_never_near_consensus()
    {
        Assert.Equal(Consensus.None, Fib("3", "5", "8").Consensus);
    }

    [Fact]
    public void A_non_numeric_vote_prevents_near_consensus()
    {
        Assert.Equal(Consensus.None, Fib("5", "8", "?").Consensus);
        Assert.Equal(Consensus.None, Fib("5", "?").Consensus);
    }

    [Fact]
    public void Neighbouring_is_measured_among_numeric_cards_so_question_mark_does_not_count_as_a_step()
    {
        // In the custom deck "?" sits between 8 and 13 in the list, but numerically 8 and 13 are neighbours.
        var deck = Decks.For(DeckKind.Custom, "[\"8\",\"?\",\"13\"]");

        var stats = VoteStats.Compute(deck, ["8", "13"]);

        Assert.Equal(Consensus.Near, stats.Consensus);
    }

    [Fact]
    public void Average_uses_assigned_values_on_a_custom_deck_and_skips_non_numeric_cards()
    {
        var deck = Decks.For(DeckKind.Custom, """["S=1","M=2","L=3","?"]""");

        var stats = VoteStats.Compute(deck, ["S", "L", "?"]);

        Assert.Equal(3, stats.Count);
        Assert.Equal(2, stats.NumericCount);
        Assert.Equal(2m, stats.Average);
        Assert.Equal(2m, stats.Median);
        Assert.Equal(Consensus.None, stats.Consensus);
        Assert.Equal([new CardCount("S", 1), new CardCount("L", 1), new CardCount("?", 1)], stats.Distribution);
    }

    [Fact]
    public void A_custom_deck_with_no_numeric_cards_has_no_average()
    {
        var deck = Decks.For(DeckKind.Custom, """["Red","Blue"]""");

        var stats = VoteStats.Compute(deck, ["Red", "Blue"]);

        Assert.Null(stats.Average);
        Assert.Null(stats.Median);
        Assert.Equal(0, stats.NumericCount);
        Assert.Equal(2, stats.Count);
    }
}
