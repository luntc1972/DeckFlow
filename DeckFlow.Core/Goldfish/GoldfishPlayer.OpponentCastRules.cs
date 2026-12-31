using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private void TriggerOpponentCastRules(GoldfishPlayer caster, string scope, Cost? pending, ReadOnlySpan<int> unavailable)
    {
        if (!_models.HasOpponentCastRules || _triggers is null || Driver.Finished)
        {
            return;
        }

        // A draw can change the board. Capture eligible sources and prices before resolving this scope.
        List<int>? prices = null;
        List<(Permanent Source, GoldfishRuleAction Action)>? reactions = null;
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
                if (Driver is TableGame.Seat { Game.StackPilot: { } pilot })
                {
                    pilot.CaptureRule(this, source, action, caster);
                    continue;
                }

                if (action.Choice == "decline")
                {
                    continue;
                }

                if (action.Action != GoldfishOperation.DrawUnlessPaid)
                {
                    if (_triggers.TryReserveImmediateReaction())
                    {
                        (reactions ??= []).Add((source, action));
                    }
                    continue;
                }

                int price = action.SourcePower ? GoldfishEffects.Power(this, source) : action.Count;
                if (price > 0 && _triggers.TryReserveImmediateReaction())
                {
                    (prices ??= []).Add(price);
                }
            }
        }

        // Resolve payment offers before fixed reactions such as recruiting on the first noncreature spell.
        if (prices is not null)
        {
            foreach (int price in prices)
            {
                if (Driver.Finished)
                {
                    return;
                }

                // A combo pilot has committed its remaining mana and tap sources to the pending spells.
                // A caster who lost to an earlier reaction cannot pay for this one.
                if (caster.Driver.Finished || !caster.Mana.PayDrawTax(price, pending, unavailable))
                {
                    Draw(1);
                }
            }
        }

        if (reactions is not null)
        {
            foreach (var (source, action) in reactions)
            {
                if (Driver.Finished)
                {
                    return;
                }
                ResolveRuleAction(source, action, 1, caster);
            }
        }
    }
}
