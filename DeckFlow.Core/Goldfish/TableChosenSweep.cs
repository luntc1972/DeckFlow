using static DeckFlow.Core.Goldfish.GoldfishCard;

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

    /// <summary>Chooses a sweep using the same board test as fixed sweepers.</summary>
    internal static TableRemoval.Target Choose(TableGame.Seat caster, GoldfishCard card)
    {
        if (IsCrux(card))
        {
            return ChooseCrux(caster, card, caster.Life, 0, 0);
        }

        GoldfishPlayer player = caster.Player;
        int otherCards = player.Hand.Count;
        foreach (int id in player.Hand)
        {
            if (ReferenceEquals(player.Card(id), card))
            {
                otherCards--;
                break;
            }
        }

        return ChooseVariable(player, card, caster.Life, otherCards, 0, 0);
    }

    /// <summary>Checks whether payment must leave room for a sweep mode chosen using the remaining life.</summary>
    internal static bool NeedsLifeChoice(GoldfishPlayer player, GoldfishCard card) =>
        IsVariable(card) || (IsCrux(card) && player.Driver is TableGame.Seat);

    /// <summary>Chooses a sweep using the life and hand that will remain after the planned payment.</summary>
    internal static TableRemoval.Target ChooseAfterPayment(GoldfishPlayer player, int id, double life,
        int earlierRituals = 0, int earlierDraws = 0) =>
        player.Driver is TableGame.Seat caster && IsCrux(player.Card(id))
            ? ChooseCrux(caster, player.Card(id), life, earlierRituals, earlierDraws)
            : ChooseVariable(player, player.Card(id), life,
                player.Hand.Count - (player.Hand.Contains(id) ? 1 : 0) - earlierRituals, earlierRituals, earlierDraws);

    /// <summary>Keeps the original Dragon mode priority among survivable, worthwhile choices.</summary>
    private static TableRemoval.Target ChooseCrux(TableGame.Seat caster, GoldfishCard card, double life,
        int earlierRituals, int earlierDraws)
    {
        var dragons = new TableRemoval.Interaction(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature, Dragons: true);
        if (caster.CanSweepWith(dragons) && life > GoldfishCastForecast.Measure(caster.Player, card, removal: dragons,
                earlierCasts: earlierRituals, earlierDraws: earlierDraws).Loss)
        {
            return new(null, null, dragons, caster);
        }

        var others = dragons with { Dragons = false };
        return caster.CanSweepWith(others) && life > GoldfishCastForecast.Measure(caster.Player, card, removal: others,
            earlierCasts: earlierRituals, earlierDraws: earlierDraws).Loss ? new(null, null, others, caster) : default;
    }

    /// <summary>Finds the largest survivable sweep that is worthwhile at the current board.</summary>
    private static TableRemoval.Target ChooseVariable(GoldfishPlayer player, GoldfishCard card, double life, int otherCards,
        int earlierRituals, int earlierDraws)
    {
        TableGame.Seat? caster = player.Driver as TableGame.Seat;
        if (caster is null && player.Driver.InteractionScore(card) is not > 0)
        {
            return default;
        }

        bool dreams = card.Name == "Sickening Dreams";
        int cap = dreams ? 3 : 4;
        // Abstract rivals have no creature sizes, so only a full sweep can clear their boards.
        int minimum = caster is null ? cap : 1;
        for (int amount = dreams ? Math.Min(cap, otherCards) : cap; amount >= minimum; amount--)
        {
            var removal = new TableRemoval.Interaction(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature,
                ToughnessLimit: amount, ReducesToughness: !dreams);
            if (amount < life && (caster is null || caster.CanSweepWith(removal))
                && life > GoldfishCastForecast.Measure(player, card, removal: removal, earlierCasts: earlierRituals,
                    earlierDraws: earlierDraws).Loss)
            {
                return new(null, null, removal, caster);
            }
        }

        return default;
    }

    /// <summary>Forecasts cast-trigger losses, including one step of draw reactions.</summary>
    /// <remarks>Ignores life gained and uses the worst case for chance effects.</remarks>
    internal static int CastLifeLoss(GoldfishPlayer player, GoldfishCard spell, int earlierRituals) =>
        GoldfishCastForecast.CastLifeLoss(player, spell, earlierRituals);
}
