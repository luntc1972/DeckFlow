using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

internal static class AgentDraftLegalityText
{
    internal static string Format(AgentDraftLegalityNotice notice)
    {
        var names = string.Join(", ", notice.Cards);
        var remaining = notice.Count - notice.Cards.Count;
        var suffix = remaining > 0 ? $" and {remaining} more" : "";
        return notice.Code switch
        {
            "commander-not-eligible" when notice.Count == 1 => $"{names} cannot be a commander.",
            "commander-not-eligible" => $"These cannot be commanders: {names}{suffix}.",
            "commander-pair-not-legal" when notice.Cards.Count == 2 =>
                $"{notice.Cards[0]} and {notice.Cards[1]} cannot be paired as commanders{suffix}.",
            "banned-in-commander" => $"Banned in Commander: {names}{suffix}.",
            "not-legal-in-commander" => $"Not legal in Commander: {names}{suffix}.",
            "outside-colour-identity" => $"Outside the commanders' color identity: {names}{suffix}.",
            "duplicate-cards" => $"More than one copy: {names}{suffix}.",
            "deck-size" => $"This list has {notice.Total} cards including commanders. A Commander deck has 100.",
            "legality-unchecked" => $"Legality could not be checked for: {names}{suffix}.",
            _ => $"A legality check flagged {notice.Count} {(notice.Count == 1 ? "card" : "cards")}."
        };
    }
}
