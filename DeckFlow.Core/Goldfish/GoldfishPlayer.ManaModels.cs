using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Handles conditional mana cards whose output depends on payment or current zones.</summary>
internal sealed partial class GoldfishPlayer
{
    private int _landSacrificeTurn = -1;
    private Dictionary<Permanent, ManaColor>? _landSacrificeGrants;

    /// <summary>Chooses a sacrifice without consuming an in-progress combo piece when possible.</summary>
    internal Permanent? RitualSacrifice(HashSet<Permanent>? sacrificed = null, IReadOnlyList<Permanent>? protectedPieces = null) =>
        Board.Where(p => p.Creature && !p.Removed && sacrificed?.Contains(p) != true && protectedPieces?.Contains(p) != true)
            .OrderBy(p => IsCommander(p.Id)).ThenBy(p => Policy.IsPiece(p.Id))
            .ThenBy(p => p.Card.SacrificeMana.Amount > 0 || p.ResourceToken == GoldfishTokenType.Treasure || p.Land)
            .ThenBy(p => p.Power).FirstOrDefault();

    /// <summary>Checks for a creature when a ritual requires a sacrifice.</summary>
    internal bool CanCastManaModel(int id) => Card(id).Ritual?.SacrificeCreature != true || RitualSacrifice() is not null;

    /// <summary>Pays the nonmana portion of the cost before countermagic.</summary>
    internal void PayManaModelCost(int id, Permanent? ritualVictim)
    {
        if (Card(id).Ritual?.SacrificeCreature == true && (ritualVictim ?? RitualSacrifice()) is { } creature)
        {
            Remove(creature);
        }
    }

    /// <summary>Computes ritual amounts at forecast and resolution from the live board and graveyard.</summary>
    internal Mana RitualOutput(GoldfishCard card) => card.Ritual switch
    {
        null => card.RitualMana,
        { SacrificeLandUntilEndOfTurn: true } => default,
        { CountGraveyardCreatures: true } ritual => new Mana(ritual.Color, Graveyard.Count(id => Card(id).IsCreature)),
        { ThresholdAmount: int amount } ritual when Graveyard.Count >= 7 => new Mana(ritual.Color, amount),
        var ritual => new Mana(ritual.Color, ritual.Amount),
    };

    /// <summary>Count tapped lands only once. Another grant can add colors but cannot sacrifice any land twice.</summary>
    internal Mana RitualForecast(GoldfishCard card, HashSet<Permanent>? sacrificed = null)
    {
        if (card.Ritual is not { SacrificeLandUntilEndOfTurn: true } ritual)
        {
            return RitualOutput(card);
        }

        int lands = 0;
        foreach (var land in Board)
        {
            if (land.Land && !land.Removed && land.Tapped && sacrificed?.Contains(land) != true
                && LandSacrificeColors(land) == ManaColor.None)
            {
                lands++;
            }
        }
        return new Mana(ritual.Color, lands);
    }

    internal ManaColor LandSacrificeColors(Permanent land) =>
        _landSacrificeTurn == Driver.Turn && _landSacrificeGrants is not null
            ? _landSacrificeGrants.GetValueOrDefault(land) : ManaColor.None;

    /// <summary>Snapshots the spell's payment before cast triggers or responses can spend more mana.</summary>
    internal int SunburstCharge(GoldfishCard spell, bool free = false) =>
        !free && spell.ChargeMana ? Mana.PaidColorCount : 0;

    /// <summary>Enables temporary land sacrifice.</summary>
    private void ResolveManaModel(int id)
    {
        if (Card(id).Ritual is { SacrificeLandUntilEndOfTurn: true } ritual)
        {
            // A later entrant or a returning card is a different permanent.
            _landSacrificeGrants ??= new(ReferenceEqualityComparer.Instance);
            if (_landSacrificeTurn != Driver.Turn)
            {
                _landSacrificeGrants.Clear();
                _landSacrificeTurn = Driver.Turn;
            }
            foreach (var land in Board)
            {
                if (land.Land && !land.Removed)
                {
                    _landSacrificeGrants[land] = LandSacrificeColors(land) | ritual.Color;
                }
            }
        }
    }
}
