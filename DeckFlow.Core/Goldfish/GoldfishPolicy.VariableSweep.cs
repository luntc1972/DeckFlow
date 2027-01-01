using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPolicy
{
    private enum SweepPayment { Score, Direct, Ritual, Discard }

    private readonly record struct SweepPlan(int X, int Life, int Cards, List<int>? Rituals = null);

    // Automatic policy only. An explicit cast can still choose zero or accept lethal damage.
    // Re-evaluate after a ritual or discard resolves. Only the paid spell retains its chosen X.
    private SweepPlan PlanSweep(int id, SweepPayment payment, Cost cost, int tax = 0,
        Cost? reserve = null, Span<int> manaLeft = default)
    {
        GoldfishCard spell = _player.Card(id);
        var rule = spell.VariableSweep!;
        var caster = Driver as TableGame.Seat;
        if (caster is null ? Driver.InteractionScore(spell) is not > 0 : !caster.CanCastInteraction)
        {
            return default;
        }

        // Abstract rivals have no creature sizes. Only a full sweep clears their pressure.
        int minimum = caster is null ? rule.MaxX : 1;
        int otherCards = _player.Hand.Count - (_player.Hand.Contains(id) ? 1 : 0);
        for (int x = _player.ChooseSweepX(id); x >= minimum; x--)
        {
            int cards = rule.Cost == GoldfishVariableCost.DiscardCards ? x : 0;
            int life = caster is { ProtectedUntilUntap: true } && cards > 0 ? 0 : x;
            if (Driver.Life <= life || caster is not null && !caster.Game.IsVariableSweepWorthwhile(caster, spell, x))
            {
                continue;
            }

            switch (payment)
            {
                case SweepPayment.Score:
                    return new(x, life, cards);
                case SweepPayment.Direct:
                    if (_player.Mana.PayForSpell(spell, null, cost, tax, spend: false, reserve: reserve,
                        effectLife: life, convoke: spell.HasConvoke, manaLeft: manaLeft))
                    {
                        return new(x, life, cards);
                    }
                    break;
                case SweepPayment.Ritual:
                    var plan = _player.Mana.PlanRituals(cost, tax, reserve, excluded: id,
                        effectLife: life, manaLeft: manaLeft);
                    if (plan is not null && plan.Count + cards <= otherCards)
                    {
                        return new(x, life, cards, plan);
                    }
                    break;
                case SweepPayment.Discard:
                    if (_player.Mana.CanPayAfterDiscardMana(cost, tax, reserve, id,
                        effectLife: life, reserveCards: cards))
                    {
                        return new(x, life, cards);
                    }
                    break;
            }
        }

        return default;
    }
}
