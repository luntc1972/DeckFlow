using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Services;

internal static class LiveBracketValidator
{
    internal static string Normalize(string bracket, CommanderRuleset ruleset)
    {
        var parser = new CommanderTierReferenceParser(ruleset);
        if (string.IsNullOrWhiteSpace(bracket)
            || !parser.TryParse(bracket, out var tier, out var form))
        {
            return bracket;
        }

        if (form == CommanderTierReferenceForm.LegacyName)
        {
            throw new InvalidOperationException(parser.DescribeRetiredName(bracket, tier));
        }

        return tier.Name;
    }
}
