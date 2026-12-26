using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal enum AgentInitCardWarningReason
{
    NotFound,
    NameDiffers,
    LookupFailed
}

internal static class AgentInitCardWarnings
{
    internal static IEnumerable<string> Format(AgentCommandRunSpec input,
        IReadOnlyDictionary<Guid, AgentInitCardWarningReason> unconfirmedCards)
    {
        foreach (var group in unconfirmedCards.GroupBy(card => card.Value).OrderBy(group => group.Key))
        {
            var names = group.Select(card => input.CanonicalCards[card.Key].Name)
                .OrderBy(name => name, StringComparer.Ordinal).ToArray();
            var listed = string.Join(", ", names.Take(5));
            if (names.Length > 5)
            {
                listed += $" and {names.Length - 5} more";
            }

            var cards = names.Length == 1 ? "card" : "cards";
            var countAndNames = $"{names.Length} {cards} ({listed})";
            yield return group.Key switch
            {
                AgentInitCardWarningReason.NotFound =>
                    $"Scryfall did not find {countAndNames}. Legality is unknown. cardId must be the id of a Scryfall printing, not the Oracle ID. Correct the spec and run init again.",
                AgentInitCardWarningReason.NameDiffers =>
                    $"For {countAndNames}, the name in the spec does not match the name Scryfall has for that ID. Legality is unknown. Check both the ID and the name, correct the spec, and run init again.",
                AgentInitCardWarningReason.LookupFailed =>
                    $"Could not fully check {countAndNames} because the Scryfall lookup failed or returned no usable result. Legality or commander eligibility may be unknown. Run init again later.",
                _ => throw new ArgumentOutOfRangeException(nameof(unconfirmedCards))
            };
        }
    }
}
