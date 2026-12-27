using DeckFlow.Core.Agent;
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
            AgentDraftLegalityCodes.CommanderNotEligible when notice.Count == 1 => $"{names} cannot be a commander.",
            AgentDraftLegalityCodes.CommanderNotEligible => $"These cannot be commanders: {names}{suffix}.",
            AgentDraftLegalityCodes.CommanderPairNotLegal when notice.Cards.Count == 2 =>
                $"{notice.Cards[0]} and {notice.Cards[1]} cannot be paired as commanders{suffix}.",
            AgentDraftLegalityCodes.BannedInCommander => $"Banned in Commander: {names}{suffix}.",
            AgentDraftLegalityCodes.NotLegalInCommander => $"Not legal in Commander: {names}{suffix}.",
            AgentDraftLegalityCodes.OutsideColourIdentity => $"Outside the commanders' color identity: {names}{suffix}.",
            AgentDraftLegalityCodes.DuplicateCards => $"More than one copy: {names}{suffix}.",
            AgentDraftLegalityCodes.DeckSize => $"This list has {notice.Total} cards including commanders. A Commander deck has 100.",
            AgentDraftLegalityCodes.LegalityUnchecked => $"Legality could not be checked for: {names}{suffix}.",
            _ => $"A legality check flagged {notice.Count} {(notice.Count == 1 ? "card" : "cards")}."
        };
    }
}
