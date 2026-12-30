using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Handles conditional mana cards whose output depends on payment or current zones.</summary>
internal sealed partial class GoldfishPlayer
{
    private int _rainTurn = -1;

    /// <summary>Describes supported special mana choices.</summary>
    internal static string? ManaModel(string name) => name switch
    {
        "Talisman of Progress" or "Talisman of Creativity" or "Talisman of Hierarchy"
            => "Colorless mana or one life for colored mana.",
        "Pentad Prism" => "Sunburst from the colors available in the payment and spendable charge counters.",
        "Springleaf Drum" => "Tap an untapped creature without a mana ability alongside the Drum.",
        "Songs of the Damned" => "Black mana equal to the creature cards in the graveyard.",
        "Cabal Ritual" => "Threshold checks the graveyard before adding black mana.",
        "Culling the Weak" => "Sacrifice a creature on cast for four black mana on resolution.",
        "Rain of Filth" => "Sacrifice tapped lands for black mana when needed this turn.",
        _ => null,
    };

    /// <summary>Chooses a sacrifice without consuming an in-progress combo piece when possible.</summary>
    private Permanent? CullingVictim() => Board.Where(p => p.Creature && !p.Removed)
        .OrderBy(p => IsCommander(p.Id)).ThenBy(p => Policy.IsPiece(p.Id)).ThenBy(p => p.Power).FirstOrDefault();

    /// <summary>Requires a creature before paying for Culling the Weak.</summary>
    internal bool CanCastManaModel(int id) => Card(id).Name != "Culling the Weak" || CullingVictim() is not null;

    /// <summary>Pays the nonmana portion of the cost before countermagic.</summary>
    internal void PayManaModelCost(int id)
    {
        if (Card(id).Name == "Culling the Weak" && CullingVictim() is { } creature)
        {
            Remove(creature);
        }
    }

    /// <summary>Computes ritual amounts at forecast and resolution from the live board and graveyard.</summary>
    internal Mana RitualOutput(GoldfishCard card) => card.Name switch
    {
        "Songs of the Damned" => new Mana(ManaColor.Black, Graveyard.Count(id => Card(id).IsCreature)),
        "Cabal Ritual" => new Mana(ManaColor.Black, Graveyard.Count >= 7 ? 5 : 3),
        "Culling the Weak" => new Mana(ManaColor.Black, 4),
        "Rain of Filth" => default,
        _ => card.RitualMana,
    };

    /// <summary>Forecasts additional black mana only for lands already tapped at the time of planning.</summary>
    internal Mana RitualForecast(GoldfishCard card) => card.Name == "Rain of Filth"
        ? new Mana(ManaColor.Black, Board.Count(p => p.Land && p.Tapped))
        : RitualOutput(card);

    internal bool CanSacrificeLandForMana => _rainTurn == Driver.Turn;

    /// <summary>Enables temporary land sacrifice and puts Sunburst counters on a paid Prism.</summary>
    internal void ResolveManaModel(int id, Permanent? source, bool free)
    {
        if (Card(id).Name == "Rain of Filth")
        {
            _rainTurn = Driver.Turn;
        }
        else if (source?.Card.Name == "Pentad Prism" && !free && Mana.PaidColorCount > 0)
        {
            AddCharge(source, Mana.PaidColorCount);
        }
    }
}
