using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Uses the resources left after the pilot’s main play sequence.</summary>
internal static class GoldfishLeftovers
{
    /// <summary>Tries remaining legal plays until the pilot can make no further progress.</summary>
    internal static void Play(GoldfishPlayer player)
    {
        while (!player.Driver.Finished)
        {
            int best = FindSpell(player);
            if (best < 0)
            {
                break;
            }

            var card = player.Card(best);
            Cost cost = player.CostToPay(best, out int tax);
            if (!PayLeftover(player, best, card, cost, tax, spend: true, out var target) || !player.Cast(best, target: target))
            {
                break;
            }
        }

        if (!player.Driver.Finished && player.Driver.CanAttemptCombos)
        {
            player.Policy.CheckCombo();
        }
    }

    /// <summary>Searches for a spell the remaining mana can cover.</summary>
    private static int FindSpell(GoldfishPlayer player)
    {
        int best = -1;
        double bestValue = -1;
        for (int id = 0; id < player.CommanderCount; id++)
        {
            if (!player.CommanderInPlay[id])
            {
                Consider(id);
            }
        }

        foreach (int id in player.Hand)
        {
            Consider(id);
        }

        foreach (int id in player.WarpedExile)
        {
            Consider(id);
        }

        foreach (int id in player.PlayableExile)
        {
            Consider(id);
        }

        return best;

        // Evaluates one candidate against the current best follow-up.
        void Consider(int id)
        {
            var card = player.Card(id);
            Cost cost = player.CostToPay(id, out int tax, out bool discounted);
            double value = GoldfishPlayer.ManaNeeded(card, cost, tax, discounted);
            // Hold reactive spells that can be cast for free with a commander.
            if (card.FreeWithCommander
                || value < bestValue || (value == bestValue && player.Policy.Compare(id, best) >= 0)
                || !GoldfishPolicy.IsCastable(player, card)
                || (player.Policy.IsPiece(id) && !card.IsPermanent) || player.Policy.Score(id, card) != 0
                || player.Policy.CanExchangeHand(id, card) is false)
            {
                return;
            }

            if (PayLeftover(player, id, card, cost, tax, spend: false, out _))
            {
                best = id;
                bestValue = value;
            }
        }
    }

    /// <summary>Checks or pays for the leftover's actual casting mode.</summary>
    private static bool PayLeftover(GoldfishPlayer player, int id, GoldfishCard card, Cost cost, int tax,
        bool spend, out TableRemoval.Target target)
    {
        target = default;
        if (card.TableInteraction.Fallback == TableRemoval.Modal.DrawTwo)
        {
            player.Driver.ChooseInteraction(card, ref target);
        }

        int lifeLoss = GoldfishCastForecast.LifeLoss(player, id, target);
        return TableChosenSweep.NeedsLifeChoice(player, card)
            ? player.Mana.PaySweep(id, out target, cost, tax, spend, reserve: null, effectLife: lifeLoss, convoke: card.HasConvoke)
            : player.Mana.Pay(cost, tax, spend: spend, effectLife: lifeLoss, convoke: card.HasConvoke);
    }
}
