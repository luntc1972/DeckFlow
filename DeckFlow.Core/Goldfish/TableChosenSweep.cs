namespace DeckFlow.Core.Goldfish;

/// <summary>Selects the modeled sweep amount or creature group for spells with a choice.</summary>
internal static class TableChosenSweep
{
    /// <summary>Checks whether the spell needs a selected sweep mode.</summary>
    internal static bool IsSpecial(GoldfishCard card) => IsVariable(card) || IsCrux(card);

    /// <summary>Checks whether the spell sweeps either Dragons or other creatures.</summary>
    internal static bool IsCrux(GoldfishCard card) => card.Name == "Crux of Fate";

    /// <summary>Checks whether the spell pays a chosen amount as an additional cost.</summary>
    internal static bool IsVariable(GoldfishCard card) => card.Name is "Toxic Deluge" or "Sickening Dreams";

    /// <summary>Computes the amount using the same limits for selection and payment.</summary>
    internal static int Amount(GoldfishCard card, double life, int otherCards) => card.Name switch
    {
        "Sickening Dreams" => Math.Min(otherCards, 3),
        "Toxic Deluge" => (int)Math.Clamp(Math.Ceiling(life) - 1, 0, 4),
        _ => 0,
    };

    /// <summary>Checks whether a positive amount can be paid and survived.</summary>
    internal static bool CanUseAmount(int amount, double life) => amount > 0 && amount < life;

    /// <summary>Chooses a sweep using the same board test as fixed sweepers.</summary>
    internal static TableRemoval.Target Choose(TableGame.Seat caster, GoldfishCard card, int? cardsOutsideSpell = null)
    {
        if (IsCrux(card))
        {
            var dragons = new TableRemoval.Interaction(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature, Dragons: true);
            if (caster.CanSweepWith(dragons))
            {
                return new(null, null, dragons, caster);
            }

            var others = dragons with { Dragons = false };
            return caster.CanSweepWith(others) ? new(null, null, others, caster) : default;
        }

        GoldfishPlayer player = caster.Player;
        int otherCards = player.Hand.Count;
        if (cardsOutsideSpell is int exactCount)
        {
            otherCards = exactCount;
        }
        else
        {
            foreach (int id in player.Hand)
            {
                if (ReferenceEquals(player.Card(id), card))
                {
                    otherCards--;
                    break;
                }
            }
        }

        return ChooseVariable(caster, card, caster.Life, otherCards);
    }

    /// <summary>Chooses X using the life and hand that will remain after the planned payment.</summary>
    internal static TableRemoval.Target ChooseVariable(GoldfishPlayer player, int id, double life, int spentCards = 0) =>
        ChooseVariable(player.Driver as TableGame.Seat, player.Card(id), life,
            player.Hand.Count - (player.Hand.Contains(id) ? 1 : 0) - spentCards);

    /// <summary>Checks whether the same X is safe to pay and worth resolving at this table.</summary>
    private static TableRemoval.Target ChooseVariable(TableGame.Seat? caster, GoldfishCard card, double life, int otherCards)
    {
        int amount = Amount(card, life, otherCards);
        var removal = new TableRemoval.Interaction(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature,
            ToughnessLimit: amount, ReducesToughness: card.Name == "Toxic Deluge");
        return CanUseAmount(amount, life) && (caster is null || caster.CanSweepWith(removal)) ? new(null, null, removal, caster) : default;
    }
}
