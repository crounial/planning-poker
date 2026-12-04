namespace PlanningPoker.Domain.Voting;

/// <summary>How well a revealed round agrees.</summary>
public enum Consensus
{
    /// <summary>The votes disagree (or there are fewer than two).</summary>
    None,

    /// <summary>Two or more votes, all the same card.</summary>
    Full,

    /// <summary>All votes are numbers on two neighbouring numeric cards of the deck (for example 5 and 8).</summary>
    Near,
}

/// <param name="Card">The card label.</param>
/// <param name="Count">How many voters chose it.</param>
public sealed record CardCount(string Card, int Count);

/// <param name="Count">How many votes were cast.</param>
/// <param name="Distribution">Votes per card, in deck order. Cards nobody chose are left out.</param>
/// <param name="NumericCount">How many of the votes were numeric cards (the average and median use only these).</param>
/// <param name="Average">Mean of the numeric votes, rounded to 2 places; null when no vote was numeric.</param>
/// <param name="Median">Median of the numeric votes; null when no vote was numeric.</param>
/// <param name="Consensus">How well the round agrees.</param>
/// <param name="ConsensusCard">The shared card when <see cref="Consensus"/> is Full, else null.</param>
/// <param name="NearCards">The two neighbouring cards when <see cref="Consensus"/> is Near, else empty.</param>
public sealed record VoteStats(
    int Count,
    IReadOnlyList<CardCount> Distribution,
    int NumericCount,
    decimal? Average,
    decimal? Median,
    Consensus Consensus,
    string? ConsensusCard,
    IReadOnlyList<string> NearCards)
{
    /// <summary>Statistics for the cards chosen in one round. <paramref name="votes"/> are card labels from <paramref name="deck"/>.</summary>
    public static VoteStats Compute(IReadOnlyList<Card> deck, IReadOnlyCollection<string> votes)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(votes);

        var cards = votes
            .Select(label => Decks.Find(deck, label)
                ?? throw new ArgumentException($"'{label}' is not a card of this deck.", nameof(votes)))
            .ToList();

        var distribution = deck
            .Select(card => new CardCount(card.Label, cards.Count(c => c == card)))
            .Where(c => c.Count > 0)
            .ToList();

        var numbers = cards.Where(c => c.Value.HasValue).Select(c => c.Value!.Value).Order().ToList();
        decimal? average = numbers.Count == 0 ? null : Math.Round(numbers.Average(), 2, MidpointRounding.AwayFromZero);
        decimal? median = numbers.Count == 0 ? null : MedianOf(numbers);

        var (consensus, shared, near) = Agreement(deck, cards);
        return new VoteStats(cards.Count, distribution, numbers.Count, average, median, consensus, shared, near);
    }

    private static decimal MedianOf(List<decimal> sorted)
    {
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static (Consensus, string?, IReadOnlyList<string>) Agreement(IReadOnlyList<Card> deck, List<Card> cards)
    {
        if (cards.Count < 2)
        {
            return (Consensus.None, null, []);
        }

        var distinct = cards.Distinct().ToList();
        if (distinct.Count == 1)
        {
            return (Consensus.Full, distinct[0].Label, []);
        }

        // Near consensus: only numeric cards, exactly two distinct ones, next to each other among the deck's numeric cards.
        if (distinct.Count == 2 && distinct.All(c => c.Value.HasValue))
        {
            var numericDeck = deck.Where(c => c.Value.HasValue).ToList();
            var first = numericDeck.IndexOf(distinct[0]);
            var second = numericDeck.IndexOf(distinct[1]);
            if (first >= 0 && second >= 0 && Math.Abs(first - second) == 1)
            {
                return (Consensus.Near, null, [.. distinct.OrderBy(numericDeck.IndexOf).Select(c => c.Label)]);
            }
        }

        return (Consensus.None, null, []);
    }
}
