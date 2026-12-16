using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Models;

/// <summary>Selectable Commander bracket option used to describe expected deck power and pace.</summary>
/// <param name="Value">Current tier name posted by forms and APIs.</param>
/// <param name="Label">Human-readable bracket label shown in the UI.</param>
/// <param name="Summary">Short description of the bracket's expected deck shape.</param>
/// <param name="TurnsExpectation">Expected turn range for wins or losses in the bracket.</param>
public sealed record CommanderBracketOption(
    string Value,
    string Label,
    string Summary,
    string TurnsExpectation)
{
    /// <summary>Gets the stable Commander tier number.</summary>
    public int Number { get; init; }
}

/// <summary>Provides the Commander bracket options used by deck analysis prompts.</summary>
public static class CommanderBracketCatalog
{
    /// <summary>Gets Commander bracket options ordered by tier number.</summary>
    public static IReadOnlyList<CommanderBracketOption> Options { get; } = LoadOptions();

    /// <summary>Finds a Commander bracket option by its posted value.</summary>
    /// <param name="value">Bracket value to match, ignoring case.</param>
    /// <returns>The matching bracket option, or null when the value is unknown.</returns>
    public static CommanderBracketOption? Find(string? value)
    {
        return Options.FirstOrDefault(option => string.Equals(option.Value, value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Finds a Commander bracket option by its stable tier number.</summary>
    public static CommanderBracketOption? FindByNumber(int number)
    {
        return Options.FirstOrDefault(option => option.Number == number);
    }

    /// <summary>Returns whether the current bracket name resolves to tier five for interim cEDH behavior.</summary>
    public static bool TierFiveMeansCedh(string? bracketValue)
    {
        return Find(bracketValue)?.Number == 5;
    }

    private static IReadOnlyList<CommanderBracketOption> LoadOptions()
    {
        // Why: This static catalog has no DI, and the ruleset provider returns the same embedded ruleset.
        return CommanderRuleset.LoadEmbedded().Tiers
            .OrderBy(tier => tier.Number)
            .Select(tier => new CommanderBracketOption(
                Value: tier.Name,
                Label: $"Bracket {tier.Number}: {tier.Name}",
                Summary: DescribeLimits(tier),
                TurnsExpectation: tier.SetupTurns)
            {
                Number = tier.Number
            })
            .ToList();
    }

    private static string DescribeLimits(CommanderTier tier)
    {
        var gameChangers = tier.MaxGameChangers switch
        {
            null => "unlimited Game Changers",
            0 => "no Game Changers",
            int cap => $"at most {cap} Game Changers"
        };
        var fastMana = tier.MaxPermanentFastManaGameChangers switch
        {
            null => "no separate Permanent Fast Mana cap",
            0 => "none of them Permanent Fast Mana",
            int cap => $"at most {cap} of them Permanent Fast Mana"
        };
        var combos = tier.TwoCardCombosAllowed ? "allows" : "prohibits";
        var landDenial = tier.MassLandDenialAllowed ? "allows" : "prohibits";
        var extraTurns = tier.DeclaredMultiExtraTurnPlanAllowed ? "allows" : "prohibits";

        return $"This tier allows {gameChangers} ({fastMana}), {combos} two-card combos, {landDenial} mass land denial, and {extraTurns} declared multi-extra-turn plans.";
    }
}
