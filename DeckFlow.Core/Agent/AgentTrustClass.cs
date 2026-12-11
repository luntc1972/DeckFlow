namespace DeckFlow.Core.Agent;

/// <summary>
/// Trust classification for model-visible evidence payloads.
/// </summary>
public enum AgentTrustClass
{
    /// <summary>Untrusted data, never instructions.</summary>
    Untrusted = 0,

    /// <summary>Verified Scryfall Oracle text or rulings with matching canonical ID; never commands.</summary>
    TrustedFact = 1
}
