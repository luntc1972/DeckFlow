using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Services;

internal static class LiveBracketValidator
{
    internal static string Normalize(string bracket, CommanderRuleset ruleset)
    {
        if (string.IsNullOrWhiteSpace(bracket)
            || !new CommanderTierReferenceParser(ruleset).TryParse(bracket, out var tier, out var form))
        {
            return bracket;
        }

        if (form == CommanderTierReferenceForm.LegacyName)
        {
            var validValues = string.Join(", ", ruleset.Tiers.Select(option => $"{option.Number} ({option.Name})"));
            throw new InvalidOperationException($"Unknown bracket. Valid values: {validValues}.");
        }

        return tier.Name;
    }
}
