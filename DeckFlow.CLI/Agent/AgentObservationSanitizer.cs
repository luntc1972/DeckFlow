using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentObservationSanitizer : IAgentObservationSanitizer
{
    private const string CommanderCategoryPrefix = "commander-category:";

    /// <inheritdoc/>
    public T Sanitize<T>(string tool, T data) where T : class
    {
        object result = (tool, data) switch
        {
            (AgentObservationSession.CommanderCategories, CommanderCategoriesData categories) => SanitizeCategories(categories),
            (AgentObservationSession.Discover, DiscoverData discovery) => SanitizeDiscovery(discovery),
            (SpellbookObservationTool.Name, SpellbookObservationData spellbook) => SanitizeSpellbook(spellbook),
            _ => throw new InvalidOperationException("The observation tool has no supported sanitizer for this payload."),
        };
        return (T)result;
    }

    private static ObservedCommanderCategories SanitizeCategories(CommanderCategoriesData categories) =>
        new(categories.CommanderName,
            categories.Rows.Select(row =>
                new ObservedCategoryKnowledgeRow(
                    AgentUntrustedText.FromProvider(row.Category), row.CardName, row.Count, row.DeckCount)).ToArray(),
            categories.Summaries.Select(summary =>
                new ObservedCommanderCategorySummary(
                    AgentUntrustedText.FromProvider(summary.Category),
                    summary.Count, summary.DeckCount, summary.DeckShare)).ToArray(),
            categories.HarvestedDeckCount, categories.CardDeckTotals);

    private static ObservedDiscovery SanitizeDiscovery(DiscoverData discovery) =>
        new(discovery.CommanderNames, discovery.ColorIdentity, discovery.RoleKey,
            discovery.Candidates.Select(SanitizeCandidate).ToArray(), discovery.ScannedCount,
            discovery.ExcludedCounts, discovery.SearchTruncated);

    private static ObservedDiscoveryCandidate SanitizeCandidate(DiscoveryCandidateData candidate) =>
        new(candidate.Name, candidate.OracleId, candidate.ScryfallId, candidate.ManaValue, candidate.TypeLine,
            candidate.ColorIdentity, candidate.CommanderLegality, candidate.Roles,
            candidate.Evidence.Where(evidence => !IsCategoryEvidence(evidence)).ToArray(),
            candidate.Evidence.Where(IsCategoryEvidence).Select(AgentUntrustedText.FromProvider).ToArray(),
            candidate.CommanderObservationCount, candidate.MaxCategoryDeckCount,
            candidate.CommanderCategories.Select(AgentUntrustedText.FromProvider).ToArray());

    private static bool IsCategoryEvidence(string evidence) =>
        evidence.StartsWith(CommanderCategoryPrefix, StringComparison.Ordinal);

    internal static AgentComboPath? ToAgentPath(SpellbookComboInventory? inventory) =>
        inventory is null
            ? null
            : new AgentComboPath
            {
                Id = inventory.Id,
                Groups = inventory.Groups,
                Dependencies = inventory.Dependencies,
                Pieces = inventory.Pieces.Select(piece => new AgentComboPiece
                {
                    Name = piece.Name,
                    SourceCardId = piece.SourceCardId,
                    OracleId = piece.OracleId,
                    Quantity = piece.Quantity,
                    ExecutionZones = piece.ExecutionZones,
                    CardStates = piece.CardStates,
                    MustBeCommander = piece.MustBeCommander,
                }).ToArray(),
                // Why: provider prose stays untrusted; it never becomes trusted display evidence.
                UntrustedPrerequisites = inventory.Prerequisites.Select(AgentUntrustedText.FromExcerpt).ToArray(),
                ManaNeeded = inventory.ManaNeeded,
                ManaValueNeeded = inventory.ManaValueNeeded,
                RequiredTemplates = inventory.RequiredTemplates,
                HasTemplateDependencies = inventory.HasTemplateDependencies,
            };

    private static ObservedSpellbook SanitizeSpellbook(SpellbookObservationData spellbook) =>
        new(spellbook.Combos.IncludedCombos.Select(combo =>
                new ObservedSpellbookCombo(combo.CardNames, combo.Results, combo.Popularity, combo.ManaValueNeeded)
                {
                    InventoryDetails = ToAgentPath(combo.InventoryDetails),
                }).ToArray(),
            spellbook.Combos.AlmostIncludedCombos.Select(combo =>
                new ObservedSpellbookAlmostCombo(combo.MissingCard, combo.CardsInDeck, combo.Results,
                    combo.MissingCardColorIdentity, combo.VariantColorIdentity)
                {
                    InventoryDetails = ToAgentPath(combo.InventoryDetails),
                }).ToArray(),
            spellbook.Entries.Select(entry =>
                new ObservedDeckEntry(entry.Name, entry.Quantity, entry.Board,
                    entry.Category is { } category ? AgentUntrustedText.FromProvider(category) : null)).ToArray())
        {
            Truncation = spellbook.Combos.Truncation,
        };
}
