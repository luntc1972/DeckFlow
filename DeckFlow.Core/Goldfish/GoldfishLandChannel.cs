using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Channel from hand with a generic discount for each legendary creature controlled.</summary>
internal sealed record GoldfishLandChannel(string Line, Cost Cost, GoldfishChannelTarget Targets, bool Destroy, bool OfferLandSearch)
{
    internal bool Matches(GoldfishPlayer.Permanent target) =>
        (target.Artifact && Targets.HasFlag(GoldfishChannelTarget.Artifact))
        || (target.Creature && Targets.HasFlag(GoldfishChannelTarget.Creature))
        || (target.Card.Types.HasFlag(CardType.Enchantment) && Targets.HasFlag(GoldfishChannelTarget.Enchantment))
        || ((target.Card.IsPlaneswalker || target.Card.StartingLoyalty.HasValue) && !target.AnimatedByCounterEquipment
            && Targets.HasFlag(GoldfishChannelTarget.Planeswalker))
        || (target.Land && !target.Card.IsBasicLand && Targets.HasFlag(GoldfishChannelTarget.NonbasicLand));
}
