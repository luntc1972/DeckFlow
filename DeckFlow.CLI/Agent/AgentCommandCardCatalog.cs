using DeckFlow.Core.Agent;
using DeckFlow.Core.Models;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommandCardCatalog(IReadOnlyDictionary<Guid, AgentRunCatalogCard> cards)
    : IAgentCommanderFacts, IModularCardLegalityCatalog
{
    private readonly Dictionary<string, AgentRunCatalogCard> _byName =
        cards.Values.GroupBy(card => CardNormalizer.Normalize(card.Name), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    internal IReadOnlyDictionary<Guid, AgentRunCatalogCard> Cards { get; } = cards;

    internal IReadOnlyDictionary<Guid, string> Names { get; } =
        cards.ToDictionary(pair => pair.Key, pair => pair.Value.Name);

    /// <inheritdoc />
    public AgentCommanderFacts? GetFacts(Guid cardId) => Cards.GetValueOrDefault(cardId)?.CommanderFacts;

    /// <inheritdoc />
    public ModularCardLegalityFacts? GetFacts(string normalizedCardName) =>
        _byName.GetValueOrDefault(CardNormalizer.Normalize(normalizedCardName))?.Legality;

    internal IEnumerable<DeckEntry> EntriesFor(AgentDeckRevision revision) =>
        revision.Entries.Select(card => ToEntry(card, Names[card.CardId]));

    internal Dictionary<string, AgentResolvedCardIdentity> IdentitiesFor(AgentDeckRevision revision) =>
        revision.Entries.Select(entry => entry.CardId).Distinct()
            .ToDictionary(id => Names[id], Identity, StringComparer.Ordinal);

    internal static DeckEntry ToEntry(AgentCardQuantity card, string name) => new()
    {
        Name = name,
        NormalizedName = CardNormalizer.Normalize(name),
        Quantity = card.Quantity,
        Board = card.Zone == AgentZone.CommandZone ? "commander" : "mainboard"
    };

    internal AgentResolvedCardIdentity Identity(Guid cardId) => new()
    {
        CardId = cardId,
        ColorIdentity = Cards.GetValueOrDefault(cardId)?.Legality?.ColorIdentity
    };
}
