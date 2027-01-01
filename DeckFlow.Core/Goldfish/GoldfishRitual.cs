using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Additional casting costs and the mana instruction that runs only on resolution.</summary>
internal sealed record GoldfishRitual(ManaColor Color, int Amount, int? ThresholdAmount, bool CountGraveyardCreatures,
    bool SacrificeCreature, bool SacrificeLandUntilEndOfTurn);
