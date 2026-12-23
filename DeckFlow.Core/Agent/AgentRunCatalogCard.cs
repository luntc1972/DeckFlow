using System.Text.Json.Serialization;
using DeckFlow.Core.Modular;

namespace DeckFlow.Core.Agent;

/// <summary>Facts and canonical name for a card in an agent run catalog.</summary>
public sealed record AgentRunCatalogCard
{
    /// <summary>Gets the canonical name used for lookup and export.</summary>
    public required string Name { get; init; }

    /// <summary>Whether a card lookup verified the name, or null when provenance was not recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NameVerified { get; init; }
    /// <summary>Gets the facts used to validate a commander.</summary>
    public AgentCommanderFacts? CommanderFacts { get; init; }
    /// <summary>Gets the facts used to validate card legality.</summary>
    public ModularCardLegalityFacts? Legality { get; init; }
}
