using System.Globalization;
using System.Text.Json;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Voting;

/// <summary>The cards a room votes with, in the order they are shown.</summary>
public static class Decks
{
    public const string Unsure = "?";
    public const string Break = "\u2615"; // ☕

    public static IReadOnlyList<Card> Fibonacci { get; } =
    [
        Number("0"), Number("1"), Number("2"), Number("3"), Number("5"), Number("8"), Number("13"), Number("21"),
        new(Unsure, null), new(Break, null),
    ];

    public static IReadOnlyList<Card> TShirt { get; } =
    [
        new("XS", null), new("S", null), new("M", null), new("L", null), new("XL", null),
        new(Unsure, null), new(Break, null),
    ];

    /// <summary>
    /// The deck for a room. A custom deck's cards come from <see cref="Room.CustomDeckJson"/>; a card whose label
    /// is a plain number counts as that number, any other label has no numeric value.
    /// </summary>
    public static IReadOnlyList<Card> For(DeckKind kind, string? customDeckJson)
    {
        return kind switch
        {
            DeckKind.Fibonacci => Fibonacci,
            DeckKind.TShirt => TShirt,
            DeckKind.Custom => FromLabels(
                JsonSerializer.Deserialize<List<string>>(customDeckJson ?? "[]") ?? []),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown deck kind."),
        };
    }

    public static IReadOnlyList<Card> For(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return For(room.DeckKind, room.CustomDeckJson);
    }

    /// <summary>The card in <paramref name="deck"/> with this label (ignoring case), or null.</summary>
    public static Card? Find(IReadOnlyList<Card> deck, string? label)
    {
        ArgumentNullException.ThrowIfNull(deck);
        var wanted = (label ?? string.Empty).Trim();
        return deck.FirstOrDefault(c => string.Equals(c.Label, wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static Card Number(string label) => new(label, decimal.Parse(label, CultureInfo.InvariantCulture));

    private static List<Card> FromLabels(IEnumerable<string> labels) =>
        [.. labels.Select(label => new Card(
            label,
            decimal.TryParse(label, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null))];
}
