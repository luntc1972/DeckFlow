namespace DeckFlow.Core.Agent;

/// <summary>The card type associated with a modeled mana producer.</summary>
public enum AgentGoldfishProducerKind
{
    /// <summary>A land.</summary>
    Land,

    /// <summary>A noncreature artifact.</summary>
    Rock,

    /// <summary>A creature, including an artifact creature.</summary>
    Dork
}
