using DeckFlow.Core.Agent;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;

namespace DeckFlow.CLI.Agent;

public sealed partial class AgentObservationSession
{
    private static AgentComboInventory ProjectSpellbookInventory(
        AgentEvidence<ObservedSpellbook> evidence,
        AgentRunSpec spec,
        AgentDeckRevision revision,
        IReadOnlyList<DeckEntry> entries,
        IReadOnlyDictionary<string, AgentResolvedCardIdentity> identities)
    {
        var byName = identities.GroupBy(pair => CardNormalizer.Normalize(pair.Key), StringComparer.Ordinal)
            .Where(group => group.Select(pair => pair.Value.CardId).Distinct().Count() == 1)
            .ToDictionary(group => group.Key, group => group.First().Value.CardId, StringComparer.Ordinal);
        var submittedDeck = entries.Where(entry => IsCommander(entry)
                || entry.Board.Equals("mainboard", StringComparison.OrdinalIgnoreCase))
            .Select(entry => new AgentCardQuantity
            {
                CardId = identities[entry.Name].CardId,
                Quantity = entry.Quantity,
                Zone = IsCommander(entry) ? AgentZone.CommandZone : AgentZone.MainDeck,
            }).ToArray();

        var included = evidence.Result?.IncludedCombos.Select(combo => BindPath(
            combo.InventoryDetails, combo.CardNames, combo.Results, null, combo.ManaValueNeeded)).ToArray() ?? [];
        var almostIncluded = evidence.Result?.AlmostIncludedCombos.Select(combo => BindPath(
            combo.InventoryDetails,
            [.. combo.CardsInDeck, combo.MissingCard],
            combo.Results,
            combo.MissingCard,
            null)).ToArray() ?? [];

        // Why: A provider result for a different submission cannot establish facts about the sealed revision.
        var matchesRevision = DeckQuantities(submittedDeck).SetEquals(DeckQuantities(revision.Entries));
        return AgentComboInventory.Build(evidence, spec, revision.Entries, included, almostIncluded,
            evidence.Result?.Truncation, matchesDeckRevision: matchesRevision);

        AgentComboPath BindPath(
            AgentComboPath? details,
            IReadOnlyList<string> names,
            IReadOnlyList<string> results,
            string? missing,
            int? manaValueNeeded)
        {
            var path = details ?? new AgentComboPath();
            var pieces = path.Pieces.Count > 0 ? path.Pieces : names.Select(name => new AgentComboPiece { Name = name }).ToArray();
            return path with
            {
                Pieces = pieces.Select(piece =>
                {
                    var id = piece.Name is { } name ? byName.GetValueOrDefault(CardNormalizer.Normalize(name)) : Guid.Empty;
                    var isMissing = string.Equals(piece.Name, missing, StringComparison.OrdinalIgnoreCase);
                    return piece with
                    {
                        CardId = id == Guid.Empty ? null : id,
                        DeckZone = submittedDeck.FirstOrDefault(entry => entry.CardId == id)?.Zone,
                        IsMissing = isMissing,
                    };
                }).ToArray(),
                Results = results,
                ManaValueNeeded = manaValueNeeded ?? path.ManaValueNeeded,
            };
        }
    }

    private static HashSet<(Guid CardId, AgentZone Zone, long Quantity)> DeckQuantities(IReadOnlyList<AgentCardQuantity> deck) =>
        deck.GroupBy(entry => (entry.CardId, entry.Zone))
            .Select(group => (group.Key.CardId, group.Key.Zone, group.Sum(entry => (long)entry.Quantity))).ToHashSet();

    private static bool IsCommander(DeckEntry entry) => entry.Board.Equals("commander", StringComparison.OrdinalIgnoreCase);
}
