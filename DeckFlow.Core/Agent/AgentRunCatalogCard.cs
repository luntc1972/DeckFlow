using System.Text.Json.Serialization;
using DeckFlow.Core.Modular;

namespace DeckFlow.Core.Agent;

/// <summary>Facts and canonical name for a card in an agent run catalog.</summary>
public sealed record AgentRunCatalogCard
{
    /// <summary>Gets the canonical name used for lookup and export.</summary>
    public required string Name { get; init; }
    /// <summary>Gets the facts used to validate a commander.</summary>
    public AgentCommanderFacts? CommanderFacts { get; init; }
    /// <summary>Gets the facts used to validate card legality.</summary>
    public ModularCardLegalityFacts? Legality { get; init; }

    /// <summary>Gets the full type line, or null if it was unavailable.</summary>
    // Omitting unavailable details preserves the bytes and hash of legacy catalog blobs.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TypeLine { get; init; }
    /// <summary>Gets the printed mana cost, or null if it was unavailable. An empty string indicates no cost.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ManaCost { get; init; }
    /// <summary>Gets the card roles, or null if role data was unavailable.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Roles { get; init; }
    /// <summary>Gets the owner's categories, or null if none were supplied for this card.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Categories { get; init; }
}
