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
        foreach (int id in player.Hand)
        {
            if (ReferenceEquals(player.Card(id), card))
            {
                otherCards--;
                break;
            }
        }

        return ChooseVariable(player, card, caster.Life, otherCards, 0);
    }

    /// <summary>Chooses X using the life and hand that will remain after the planned payment.</summary>
    internal static TableRemoval.Target ChooseVariable(GoldfishPlayer player, int id, double life, int earlierRituals = 0) =>
        ChooseVariable(player, player.Card(id), life,
            player.Hand.Count - (player.Hand.Contains(id) ? 1 : 0) - earlierRituals, earlierRituals);

    /// <summary>Finds the largest survivable sweep that is worthwhile at the current board.</summary>
    private static TableRemoval.Target ChooseVariable(GoldfishPlayer player, GoldfishCard card, double life, int otherCards,
        int earlierRituals)
    {
        TableGame.Seat? caster = player.Driver as TableGame.Seat;
        if (caster is null && player.Driver.InteractionScore(card) is not > 0)
        {
            return default;
        }

        life -= CastLifeLoss(player, card, earlierRituals);
        bool dreams = card.Name == "Sickening Dreams";
        int cap = dreams ? 3 : 4;
        // Abstract rivals have no creature sizes, so only a full sweep can clear their boards.
        int minimum = caster is null ? cap : 1;
        for (int amount = dreams ? Math.Min(cap, otherCards) : cap; amount >= minimum; amount--)
        {
            if (amount >= life || (dreams && amount + DiscardLifeLoss(player, caster, amount, earlierRituals + 1) >= life))
            {
                continue;
            }

            var removal = new TableRemoval.Interaction(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature,
                ToughnessLimit: amount, ReducesToughness: !dreams);
            if (caster is null || caster.CanSweepWith(removal))
            {
                return new(null, null, removal, caster);
            }
        }

        return default;
    }

    /// <summary>Forecasts direct cast-trigger losses for a sweep or a ritual that will fund it.</summary>
    /// <remarks>Trigger chains such as an Archmage Emeritus draw causing Sheoldred to drain the caster are excluded.</remarks>
    internal static int CastLifeLoss(GoldfishPlayer player, GoldfishCard spell, int earlierRituals)
    {
        int loss = player.SpellsCastThisTurn + earlierRituals == 1 && player.ControlsLotho() ? 1 : 0;
        loss += player.OwnCastLifeLoss(spell, earlierRituals + 1);
        if (player.Driver is TableGame.Seat caster)
        {
            foreach (TableGame.Seat rival in caster.Game.Seats)
            {
                if (rival == caster || rival.Loss is not null)
                {
                    continue;
                }

                GoldfishPlayer listener = rival.Player;
                // A queued opponent-cast drain can resolve even after the sweep removes its source.
                if (listener.HasOpponentCastEvents)
                {
                    loss += listener.QueuedLifeLoss(Trigger.OpponentCastsSpell, own: false);
                }

                if (!spell.IsCreature && listener.HasOpponentNoncreatureCastRules)
                {
                    loss += listener.QueuedLifeLoss(Trigger.OpponentNoncreatureCast, own: false);
                }
            }
        }

        return loss;
    }

    /// <summary>Forecasts direct losses from paying the chosen discard cost.</summary>
    private static int DiscardLifeLoss(GoldfishPlayer player, TableGame.Seat? caster, int amount, int additionalCasts)
    {
        int loss = player.DiscardLifeLoss(amount, own: true, additionalCasts);
        if (caster is not null)
        {
            foreach (TableGame.Seat rival in caster.Game.Seats)
            {
                if (rival != caster && rival.Loss is null)
                {
                    loss += rival.Player.DiscardLifeLoss(amount, own: false);
                }
            }
        }

        return loss;
    }
}
