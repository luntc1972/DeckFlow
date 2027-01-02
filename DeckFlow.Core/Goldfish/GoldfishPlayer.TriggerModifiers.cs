using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // Each matching static ability contributes once, even when a source has both listed types.
    private int AdditionalTriggers(Permanent source, bool instantOrSorcery = false)
    {
        if (!_models.HasAdditionalTriggers)
        {
            return 0;
        }

        int extra = 0;
        foreach (var grantor in Board)
        {
            if (grantor.Removed || grantor.Land)
            {
                continue;
            }
            foreach (var effect in grantor.Card.Effects)
            {
                if (effect.Kind != EffectKind.AdditionalTrigger || !grantor.IsActive(effect))
                {
                    continue;
                }
                if (effect.TriggeredByInstantOrSorcery ? instantOrSorcery
                    : (effect.TriggerSourceType is { } type && source.Card.IsCreatureType(type))
                        || (source != grantor && effect.OtherTriggerSourceType is { } other && source.Card.IsCreatureType(other)))
                {
                    extra++;
                }
            }
        }
        return extra;
    }

    internal void RemoveTimeCounter(Permanent source)
    {
        if (source.TimeCounters > 0 && !source.Removed && Board.Contains(source) && --source.TimeCounters == 0)
        {
            FireSourceEvent(source, Trigger.LastTimeCounterRemoved);
        }
    }

    internal bool LegalCounterPermanent(Permanent source, Permanent target) =>
        !target.Removed && Board.Contains(target) && (target.Creature
            ? GoldfishCounterEngineCards.CanTargetControlledCreature(this, source, target)
            : GoldfishCounterEngineCards.CanTargetForCounter(source, target));

    internal Permanent? ChooseCounterPermanent(Permanent source)
    {
        Permanent? best = null;
        int priority = -1;
        foreach (var target in Board)
        {
            int score = target.LoyaltyCounters > 0 ? 3 : target.PowerCounters > 0 ? 2 : target.CounterCount > 0 ? 1 : 0;
            if (score > priority && LegalCounterPermanent(source, target))
            {
                best = target;
                priority = score;
            }
        }
        return best;
    }

    // The target is fixed on placement. The kind must exist when the instruction resolves.
    internal void AddExistingCounter(Permanent source, Permanent target)
    {
        if (!LegalCounterPermanent(source, target))
        {
            return;
        }
        if (target.LoyaltyCounters > 0)
        {
            target.LoyaltyCounters += CounterAmount(target.Card, 1);
            RecordCounterPlacement(target, 1);
        }
        else if (target.PowerCounters > 0)
        {
            GoldfishEffects.AddPowerCounters(this, target, 1);
        }
        else if (target.Charge > 0)
        {
            AddCharge(target, 1);
        }
        else if (target.TimeCounters > 0)
        {
            target.TimeCounters += CounterAmount(target.Card, 1);
            RecordCounterPlacement(target, 1);
        }
        else if (target.ForeshadowCounters > 0)
        {
            target.ForeshadowCounters += CounterAmount(target.Card, 1);
            RecordCounterPlacement(target, 1);
        }
        else if (target.LoreCounters > 0)
        {
            PlaceLore(target, 1);
        }
    }
}
