using System.Globalization;
using System.Text.Json;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Voting;

/// <summary>The cards a room votes with, in the order they are shown.</summary>
public static class Decks
{
    public const string Unsure = "?";
    public const string Break = "\u2615"; // ☕
    public const int MaxLabelLength = 32;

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
    /// The deck for a room. A custom deck's cards come from <see cref="Room.CustomDeckJson"/>. Each entry is a
    /// label, or <c>Label=number</c> to give a non-numeric label a value for the average (for example <c>S=1</c>).
    /// A label that is itself a plain number counts as that number.
    /// </summary>
    public static IReadOnlyList<Card> For(DeckKind kind, string? customDeckJson)
    {
        return kind switch
        {
            DeckKind.Fibonacci => Fibonacci,
            DeckKind.TShirt => TShirt,
            DeckKind.Custom => FromStored(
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

    /// <summary>
    /// Reads one custom-card entry: a label, a plain number, or <c>Label=number</c>.
    /// On success, <paramref name="stored"/> is the normalized form to keep in the room's deck list.
    /// </summary>
    public static bool TryParse(string? raw, out Card card, out string stored, out string? error)
    {
        card = null!;
        stored = string.Empty;
        error = null;
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            error = "Each card must be 1 to 32 characters.";
            return false;
        }

        var eq = text.IndexOf('=', StringComparison.Ordinal);
        string label;
        decimal? value;
        if (eq < 0)
        {
            label = text;
            value = ParseNumber(label);
        }
        else
        {
            label = text[..eq].Trim();
            var number = text[(eq + 1)..].Trim();
            if (label.Length == 0 || number.Length == 0 || ParseNumber(number) is not { } parsed)
            {
                error = "After =, write a number (for example S=1).";
                return false;
            }

            value = parsed;
        }

        if (label.Length is 0 or > MaxLabelLength || label.Any(char.IsControl))
        {
            error = $"Each card must be 1 to {MaxLabelLength} characters.";
            return false;
        }

        card = new Card(label, value);
        stored = Format(card);
        return true;
    }

    /// <summary>The form stored for a card: the label alone, or <c>Label=number</c> when a value was assigned.</summary>
    public static string Format(Card card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Value is not { } value)
        {
            return card.Label;
        }

        // A label that already is that number does not need "=n".
        if (ParseNumber(card.Label) is { } implied && implied == value)
        {
            return card.Label;
        }

        return $"{card.Label}={value.ToString(CultureInfo.InvariantCulture)}";
    }

    private static Card Number(string label) => new(label, decimal.Parse(label, CultureInfo.InvariantCulture));

    private static decimal? ParseNumber(string text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static List<Card> FromStored(IEnumerable<string> entries)
    {
        var cards = new List<Card>();
        foreach (var entry in entries)
        {
            if (!TryParse(entry, out var card, out _, out var error))
            {
                throw new ArgumentException($"Invalid custom card '{entry}': {error}");
            }

            cards.Add(card);
        }

        return cards;
    }
}
