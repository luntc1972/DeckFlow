namespace DeckFlow.Core.Commander;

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
