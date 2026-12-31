using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed record GoldfishCardFilter(CardType Types, bool Basic, bool Legendary, string[] Subtypes,
    bool? Tapped, bool ExcludeSource, GoldfishCardFilter[] Alternatives)
{
    internal bool? Noncreature { get; init; }

    // Only known land subtypes prove a search can safely put its result onto the battlefield.
    private static readonly string[] LandSubtypes = ["plains", "island", "swamp", "mountain", "forest", "planet"];

    internal IEnumerable<string> SearchSubtypes() => Subtypes.Concat(Alternatives.SelectMany(filter => filter.SearchSubtypes()));

    internal bool LandsOnly => Types.HasFlag(CardType.Land) || Subtypes.Any(subtype => LandSubtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase))
        || (Alternatives.Length > 0 && Alternatives.All(filter => filter.LandsOnly));

    internal bool Matches(GoldfishCard card) => Matches(card, card.IsCreature, null, false);

    internal bool Matches(GoldfishPlayer.Permanent target, GoldfishPlayer.Permanent source) =>
        Matches(target.Card, target.Creature, target.Tapped, ReferenceEquals(source, target));

    private bool Matches(GoldfishCard card, bool creature, bool? tapped, bool source)
    {
        CardType types = creature ? card.Types | CardType.Creature : card.Types & ~CardType.Creature;
        if (Noncreature == creature || (types & Types) != Types || (Basic && !card.IsBasicLand) || (Legendary && !card.IsLegendary)
            || (Tapped.HasValue && Tapped != tapped) || (ExcludeSource && source))
        {
            return false;
        }

        foreach (string subtype in Subtypes)
        {
            if (!card.Subtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        foreach (GoldfishCardFilter alternative in Alternatives)
        {
            if (alternative.Matches(card, creature, tapped, source))
            {
                return true;
            }
        }

        return Alternatives.Length == 0;
    }
}
