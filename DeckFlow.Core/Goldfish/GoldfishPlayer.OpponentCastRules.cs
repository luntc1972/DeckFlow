using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private void OfferDrawPayments(GoldfishPlayer caster, string scope, Cost? pending, ReadOnlySpan<int> unavailable)
    {
        if (!_models.HasOpponentCastRules || _triggers is null || Driver.Finished || caster.Driver.Finished)
        {
            return;
        }

        // A draw can change the board. Capture each eligible source and its price before resolving any draws.
        List<int>? prices = null;
        foreach (var source in Board)
        {
            if (source.Removed || source.Land || source.Card.Rules.Count == 0)
            {
                continue;
            }

            foreach (var rule in source.Card.Rules)
            {
                if (rule.When != GoldfishRuleEvent.OpponentCastsSpell || rule.Scope != scope || source.Charge < rule.MinimumCharge)
                {
                    continue;
                }

                var action = rule.Actions[0];
                if (action.Choice == "decline")
                {
                    continue;
                }

                int price = action.SourcePower ? GoldfishEffects.Power(this, source) : action.Count;
                if (price > 0 && _triggers.TryReserveImmediateReaction())
                {
                    (prices ??= []).Add(price);
                }
            }
        }

        if (prices is null)
        {
            return;
        }

        foreach (int price in prices)
        {
            if (Driver.Finished || caster.Driver.Finished)
            {
                break;
            }

            // A combo pilot has committed its remaining mana and tap sources to the pending spells.
            if (!caster.Mana.PayDrawTax(price, pending, unavailable))
            {
                Draw(1);
            }
        }
    }
}
