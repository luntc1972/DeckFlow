using DeckFlow.Core.Commander;
using DeckFlow.Core.Exporting;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Modular;

namespace DeckFlow.Core.Agent;

internal static class AgentDraftLegality
{
    private static bool? FrontHasPowerToughness(ScryfallCard card)
    {
        // Why: A back face cannot supply a power/toughness box for its front face.
        var (power, toughness) = card.CardFaces?.FirstOrDefault() is { } front
            ? (front.Power, front.Toughness)
            : (card.Power, card.Toughness);

        return (power, toughness) switch
        {
            (not null, not null) => true,
            (null, null) => false,
            _ => null
        };
    }

    internal static IReadOnlyList<AgentDraftLegalityWarning> Evaluate(
        IReadOnlyList<(ScryfallCard Card, long Quantity, bool IsCommander)> cards, long total)
    {
        var warnings = new List<AgentDraftLegalityWarning>();
        var commanders = cards.Where(entry => entry.IsCommander).Select(entry => entry.Card).ToArray();
        var commanderFacts = commanders.Select(card => new AgentCommanderFacts
        {
            TypeLine = card.TypeLine,
            HasPowerToughness = FrontHasPowerToughness(card),
            OracleText = card.OracleText ?? card.CardFaces?.FirstOrDefault()?.OracleText,
            Keywords = card.Keywords,
            FaceTexts = card.CardFaces?.Select(face => face.OracleText).ToArray() ?? []
        }).ToArray();
        var knownCommanders = commanderFacts.Select(AgentCommanderPairEligibility.IsKnown).ToArray();
        Add(AgentDraftLegalityCodes.CommanderNotEligible, commanders.Where((_, index) => knownCommanders[index]
            && (!AgentCommanderPairEligibility.IsEligible(commanderFacts[index])
                || (commanders.Length == 1 && AgentCommanderPairEligibility.IsBackground(commanderFacts[index])))));
        if (commanders.Length == 2 && knownCommanders.All(known => known)
            && !AgentCommanderPairEligibility.IsCompatible(commanderFacts[0], commanders[0].Name,
                commanderFacts[1], commanders[1].Name))
        {
            Add(AgentDraftLegalityCodes.CommanderPairNotLegal, commanders);
        }

        var checkedCards = cards.Select(entry =>
        {
            var card = entry.Card;
            var status = card.Legalities?.GetValueOrDefault("commander");
            var facts = string.IsNullOrWhiteSpace(status) || card.ColorIdentity is null
                ? null
                : ModularCardLegalityRules.CreateFacts(card.Name, card.TypeLine,
                    (card.CardFaces ?? []).Select(face => face.OracleText).Prepend(card.OracleText).ToArray(),
                    card.ColorIdentity, card.Legalities);
            return (Card: card, entry.Quantity, Facts: facts, NotLegal:
                string.Equals(status, CommanderLegalityStatus.NotLegal, StringComparison.OrdinalIgnoreCase));
        }).ToArray();

        Add(AgentDraftLegalityCodes.BannedInCommander, checkedCards.Where(entry => entry.Facts?.IsBanned == true && !entry.NotLegal)
            .Select(entry => entry.Card));
        Add(AgentDraftLegalityCodes.NotLegalInCommander, checkedCards.Where(entry => entry.Facts is not null && entry.NotLegal)
            .Select(entry => entry.Card));

        if (commanders.All(card => card.ColorIdentity is not null))
        {
            var identity = commanders.SelectMany(card => card.ColorIdentity!).ToHashSet(StringComparer.Ordinal);
            Add(AgentDraftLegalityCodes.OutsideColourIdentity, checkedCards.Where(entry => entry.Facts is not null
                && CommanderIdentityCheck.IsWithinCommanderIdentity(entry.Facts.ColorIdentity, identity)
                    == CommanderIdentityCheckResult.Illegal).Select(entry => entry.Card));
        }

        Add(AgentDraftLegalityCodes.DuplicateCards, checkedCards.Where(entry =>
                entry.Facts?.ExceedsCopyLimit((int)Math.Min(entry.Quantity, int.MaxValue)) == true
                || (entry.Quantity > int.MaxValue && entry.Facts?.MaxCopies == int.MaxValue))
            .Select(entry => entry.Card));
        if (total != DeckLegality.CommanderDeckSize)
        {
            warnings.Add(new AgentDraftLegalityWarning { Code = AgentDraftLegalityCodes.DeckSize, Cards = [], Total = total });
        }

        var uncheckedCards = checkedCards.Where(entry => entry.Facts is null).Select(entry => entry.Card).ToHashSet();
        uncheckedCards.UnionWith(commanders.Where((_, index) => !knownCommanders[index]));
        Add(AgentDraftLegalityCodes.LegalityUnchecked, cards.Select(entry => entry.Card).Where(uncheckedCards.Contains));
        return warnings;

        void Add(string code, IEnumerable<ScryfallCard> affected)
        {
            var names = affected.Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (names.Length > 0)
            {
                warnings.Add(new AgentDraftLegalityWarning { Code = code, Cards = names });
            }
        }
    }
}
