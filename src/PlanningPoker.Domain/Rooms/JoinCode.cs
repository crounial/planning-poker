using System.Security.Cryptography;

namespace PlanningPoker.Domain.Rooms;

/// <summary>Generates and normalizes short, shareable room codes.</summary>
public static class JoinCode
{
    public const int Length = 6;

    // No 0/O, 1/I/L: easy to read aloud and to type from a screen share.
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string Generate()
    {
        return RandomNumberGenerator.GetString(Alphabet, Length);
    }

    /// <summary>Trims and upper-cases user input so "abc234 " matches "ABC234".</summary>
    public static string Normalize(string? input)
    {
        return (input ?? string.Empty).Trim().ToUpperInvariant();
    }

    /// <summary>True when the normalized code has the right length and only alphabet characters.</summary>
    public static bool IsWellFormed(string normalized)
    {
        ArgumentNullException.ThrowIfNull(normalized);
        return normalized.Length == Length && normalized.All(c => Alphabet.Contains(c, StringComparison.Ordinal));
    }
}
