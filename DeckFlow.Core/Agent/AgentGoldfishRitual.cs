using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>A single-use mana effect on an instant or sorcery.</summary>
/// <param name="NetMana">The produced mana count minus the spell's mana value.</param>
/// <param name="Colors">The fixed output, with one color per mana unit produced before subtracting the cost.</param>
public sealed record AgentGoldfishRitual(
    int NetMana,
    IReadOnlyList<ManaColor> Colors) : AgentGoldfishEffect(AgentGoldfishEffectSource.CardFacts);
