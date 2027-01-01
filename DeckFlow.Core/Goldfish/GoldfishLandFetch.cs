using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tap and sacrifice this land to search for a matching land, put it onto the battlefield and shuffle.</summary>
internal sealed record GoldfishLandFetch(bool BasicOnly, ManaColor Types, bool EntersTapped, int PayLife, int UntapAtLands)
{
    internal bool Matches(GoldfishCard target) => target.IsLand && (!BasicOnly || target.IsBasicLand)
        && (Types == ManaColor.None || (target.LandTypes & Types) != ManaColor.None);
}
