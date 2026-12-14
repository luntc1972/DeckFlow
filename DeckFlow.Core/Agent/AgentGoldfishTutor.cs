namespace DeckFlow.Core.Agent;

/// <summary>A library search that moves the found card and shuffles the library.</summary>
/// <param name="Restriction">The permitted target card type.</param>
/// <param name="Destination">Where to put the found card.</param>
public sealed record AgentGoldfishTutor(
    AgentGoldfishTutorRestriction Restriction,
    AgentGoldfishTutorDestination Destination) : AgentGoldfishEffect(AgentGoldfishEffectSource.CardFacts);
