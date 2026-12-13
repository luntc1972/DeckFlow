using DeckFlow.Core.Agent;
using DeckFlow.Core.Models;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommandCardCatalog(IReadOnlyDictionary<Guid, AgentCommandCardCatalog.Card> cards)
    : IAgentCommanderFacts, IModularCardLegalityCatalog
{
    internal const string BlobKind = "deckflow.agent.card-catalog.v2";

    private readonly Dictionary<string, Card> _byName =
        cards.Values.GroupBy(card => Normalize(card.Name), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    internal IReadOnlyDictionary<Guid, string> Names { get; } =
        cards.ToDictionary(pair => pair.Key, pair => pair.Value.Name);

    /// <inheritdoc />
    public AgentCommanderFacts? GetFacts(Guid cardId) => cards.GetValueOrDefault(cardId)?.CommanderFacts;

    /// <inheritdoc />
    public ModularCardLegalityFacts? GetFacts(string normalizedCardName) =>
        _byName.GetValueOrDefault(Normalize(normalizedCardName))?.Legality;

    internal static string Normalize(string name) => CardNormalizer.Normalize(name);

    internal static DeckEntry ToEntry(AgentCardQuantity card, string name) => new()
    {
        Name = name,
        NormalizedName = Normalize(name),
        Quantity = card.Quantity,
        Board = card.Zone == AgentZone.CommandZone ? "commander" : "mainboard"
    };

    internal AgentResolvedCardIdentity Identity(Guid cardId) => new()
    {
        CardId = cardId,
        ColorIdentity = cards.GetValueOrDefault(cardId)?.Legality?.ColorIdentity
    };

    internal sealed record Snapshot(string Kind, IReadOnlyDictionary<Guid, Card> Cards);

    internal sealed record Card
    {
        /// <summary>Gets the canonical name used for lookup and export.</summary>
        public required string Name { get; init; }
        /// <summary>Gets the facts used to validate a commander.</summary>
        public AgentCommanderFacts? CommanderFacts { get; init; }
        /// <summary>Gets the facts used to validate card legality.</summary>
        public ModularCardLegalityFacts? Legality { get; init; }
    }
}
