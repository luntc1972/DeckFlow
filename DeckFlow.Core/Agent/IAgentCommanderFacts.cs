namespace DeckFlow.Core.Agent;

/// <summary>
/// Supplies already-resolved rules facts for commander-slot cards by canonical card ID.
/// </summary>
public interface IAgentCommanderFacts
{
    /// <summary>Returns facts for the canonical card, or null when facts are unavailable.</summary>
    AgentCommanderFacts? GetFacts(Guid cardId);
}
