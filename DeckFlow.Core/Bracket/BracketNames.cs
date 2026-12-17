using System.Globalization;
using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Bracket;

/// <summary>Shared bracket names and labels from the embedded Commander ruleset.</summary>
public static class BracketNames
{
    // Why: This static formatter has no DI, and the ruleset provider uses the same embedded snapshot.
    private static readonly CommanderRuleset Ruleset = CommanderRuleset.LoadEmbedded();

    /// <summary>The ruleset's supported bracket values and numbered labels in tier order.</summary>
    public static IReadOnlyList<(int Value, string Label)> Options { get; } =
        Array.AsReadOnly(Ruleset.Tiers
            .OrderBy(tier => tier.Number)
            .Select(tier => (
                Value: tier.Number,
                Label: string.Create(CultureInfo.InvariantCulture, $"B{tier.Number} {tier.Name}")))
            .ToArray());

    /// <summary>Returns the ruleset tier name or an invariant numbered label for an unsupported bracket.</summary>
    public static string Name(int bracket) => Ruleset.TryGetTier(bracket, out var tier)
        ? tier.Name
        : string.Create(CultureInfo.InvariantCulture, $"B{bracket}");

    /// <summary>Returns the numbered ruleset tier label, or null for an unset or unsupported bracket.</summary>
    public static string? Label(int? bracket) => bracket is int number && number >= 1 && number <= Options.Count
        ? Options[number - 1].Label
        : null;
}
