using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Mana a land, rock, or dork can produce.</summary>
/// <param name="Kind">The producer's card type.</param>
/// <param name="Amount">The number of mana units in each option.</param>
/// <param name="ColorOptions">The possible outputs. Each option lists one color per mana unit.
/// One mana of any color has five options, one for each color.</param>
public sealed record AgentGoldfishManaProducer(
    AgentGoldfishProducerKind Kind,
    int Amount,
    IReadOnlyList<IReadOnlyList<ManaColor>> ColorOptions) : AgentGoldfishEffect(AgentGoldfishEffectSource.CardFacts);
