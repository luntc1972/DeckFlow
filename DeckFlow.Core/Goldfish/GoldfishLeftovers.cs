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
            if (!player.Mana.Pay(player.CostToPay(best, out int tax), tax, effectLife: GoldfishPolicy.LifeLoss(player, best),
                convoke: card.HasConvoke) || !player.Cast(best))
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
                || player.Policy.CanExchangeWithJeskaiWill(id, card) is false)
            {
                return;
            }

            if (player.Mana.Pay(cost, tax, spend: false, effectLife: GoldfishPolicy.LifeLoss(player, id),
                convoke: card.HasConvoke))
            {
                best = id;
                bestValue = value;
            }
        }
    }
}
