namespace PlanningPoker.Domain.Voting;

/// <summary>One card in a deck. <see cref="Value"/> is null for cards that are not a number, such as "?" or "XL".</summary>
public sealed record Card(string Label, decimal? Value);
