namespace DeckFlow.Core.Agent;

/// <summary>
/// Named providers; no arbitrary endpoint is authorized.
/// </summary>
public enum AgentProvider
{
    /// <summary>Pinned or configured local data.</summary>
    Local = 0,

    /// <summary>Read-only production category API.</summary>
    ProductionCategories = 1,

    /// <summary>Scryfall card facts.</summary>
    Scryfall = 2,

    /// <summary>Spellbook known combo data.</summary>
    Spellbook = 3,

    /// <summary>EDHREC commander recommendations.</summary>
    Edhrec = 4
}
