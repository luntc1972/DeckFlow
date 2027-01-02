using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // Count a targeted drain only when the caster is the sole legal opponent. Read the same pre-death
    // listeners as QueueCreatureDeaths, including the victim, without enqueuing an event.
    internal int ForecastOpposingDeathLoss(Permanent victim, TableGame.Seat caster)
    {
        int loss = 0;
        foreach (Permanent source in Board)
        {
            if (source.Removed)
            {
                continue;
            }
            foreach (var effect in source.Card.Effects)
            {
                if ((effect.Kind == EffectKind.OpponentLifeLoss
                        || (effect.Kind == EffectKind.TargetOpponentLifeLoss && IsOnlyTarget(caster)))
                    && effect is { Amount: > 0, Approximation: null, TriggerPayment: null }
                    && !effect.AmountFromDamage && !effect.AmountFromLifeEvent && !effect.AmountFromX && !effect.AmountFromSourcePower
                    && (MatchesQueuedEffect(source, effect, Trigger.CreatureDies, victim)
                        || (source == victim && MatchesQueuedEffect(source, effect, Trigger.SelfDies, victim))))
                {
                    loss += effect.Amount;
                }
            }
        }
        return loss;
    }

    private bool IsOnlyTarget(TableGame.Seat caster)
    {
        foreach (var seat in caster.Game.Seats)
        {
            if (seat.Player != this && seat != caster && caster.Game.CanShootPlayer(seat))
            {
                return false;
            }
        }
        return caster.Game.CanShootPlayer(caster);
    }

    // Death triggers are above the ritual on the stack. Their creatures can pay the NEXT spell's
    // cost, never the spell for which the dying creature was sacrificed.
    internal int ForecastDeathTokens(Permanent victim, HashSet<Permanent>? alreadyGone)
    {
        int count = 0;
        foreach (Permanent source in Board)
        {
            if (source.Removed || source.Land || alreadyGone?.Contains(source) == true)
            {
                continue;
            }
            foreach (var effect in source.Card.Effects)
            {
                if (effect is { Amount: > 0, Approximation: null, Kind: EffectKind.Afterlife or EffectKind.Tokens }
                    && MatchesQueuedEffect(source, effect, Trigger.CreatureDies, victim))
                {
                    count += effect.Amount;
                }
            }
        }
        return count;
    }
}
