using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    /// <summary>Whether this deck can react to creature deaths.</summary>
    internal bool ForecastsDeaths => _models.HasForecastDeathEvents || _models.HasForecastDeathTokens;

    /// <summary>Counts the chosen additional-cost sacrifice before the spell resolves.</summary>
    internal GoldfishCastForecast.Events ForecastSpellSacrifice(GoldfishCard card, bool countDraws, int additionalCasts)
    {
        if (!ForecastsDeaths)
        {
            return default;
        }

        Permanent? victim = card.Name switch
        {
            "Diabolic Intent" => IntentVictim(),
            "Culling the Weak" => CullingVictim(),
            _ => null,
        };
        return victim is null ? default : ForecastSingleDeath(victim, this, additionalCasts, countDraws);
    }

    /// <summary>Counts deaths caused by a spell resolving outside its ordinary removal interaction.</summary>
    internal GoldfishCastForecast.Events ForecastResolutionDeaths(GoldfishCard card, bool countDraws, int additionalCasts,
        int walkingBallistaX)
    {
        if (ForecastsDeaths && Driver is TableGame.Seat && TableGame.IsWalkingBallista(card)
            && (card.Toughness ?? card.Power) + walkingBallistaX <= 0)
        {
            return ForecastQueuedEvent(Trigger.CreatureDies, own: true, additionalCasts, countDraws);
        }

        if (Driver is not TableGame.Seat caster || !caster.Game.HasForecastDeathReactions
            || card.Name != "Chandra's Ignition" || RalTarget() is not { } source)
        {
            return default;
        }

        int damage = GoldfishEffects.Power(this, source);
        GoldfishCastForecast.Events events = default;
        if (damage <= 0)
        {
            return events;
        }

        foreach (TableGame.Seat seat in caster.Game.Seats)
        {
            GoldfishPlayer player = seat.Player;
            if (seat.Loss is not null || !player.ForecastsDeaths)
            {
                continue;
            }

            var victims = player.IgnitionVictims(source, damage).ToArray();
            if (victims.Length > 0)
            {
                events += player.ForecastSimultaneousDeaths(victims, this, additionalCasts, countDraws);
            }
        }

        return events;
    }

    /// <summary>Counts the reactions to the chosen removal target and its rider.</summary>
    internal GoldfishCastForecast.Events ForecastRemoval(TableGame.Seat caster, TableRemoval.Target target, bool countDraws,
        int additionalCasts)
    {
        if ((!caster.Game.HasForecastDeathReactions && !caster.Game.HasForecastLifeGainReactions
                && !caster.Game.HasAnyPlayerCreatureEntryEvents && !caster.Game.HasForecastRivalEntryReactions
                && !_models.HasForecastCreatureEntryEvents && !HasTokenBatchEvents)
            || target.Controller is not { Loss: null } controller || target.Permanent is not { Removed: false } victim)
        {
            return default;
        }

        TableRemoval.Interaction removal = target.Removal;
        GoldfishPlayer player = controller.Player;
        if (removal.Kind != TableRemoval.Kind.Targeted || removal.Bounces || removal.Rider is "Chaos Warp" or "Slip Out the Back"
            || (caster != controller && TableProtection.IsActive(player, victim))
            || (removal.Fallback != TableRemoval.Modal.None && !removal.Matches(controller, victim, target.Caster)))
        {
            return default;
        }

        if (removal.Exile)
        {
            return new(caster != controller && removal.ControllerGainsLifeEqualToPower && victim.Creature
                ? player.ForecastLifeGain(GoldfishEffects.Power(player, victim), excluded: victim) : 0, 0);
        }

        bool destroyed = !TableProtection.IsIndestructible(player, victim);
        var events = victim.Creature && destroyed
            ? player.ForecastSingleDeath(victim, this, additionalCasts, countDraws) : default;
        if (removal.Rider == "Rapid Hybridization")
        {
            events += player.ForecastTokenBatch(1, additionalCasts, countDraws, pilot: this, excluded: destroyed ? victim : null);
        }

        return events;
    }

    /// <summary>Counts listeners when a single creature dies, including listeners on that creature.</summary>
    private GoldfishCastForecast.Events ForecastSingleDeath(Permanent victim, GoldfishPlayer pilot, int additionalCasts, bool countDraws)
    {
        if (!ForecastsDeaths || _triggers is null)
        {
            return default;
        }

        GoldfishCastForecast.Events events = default;
        foreach (Permanent source in Board)
        {
            if (source.Removed || !CanQueueFrom(source, Trigger.CreatureDies))
            {
                continue;
            }

            foreach (Effect effect in source.Card.Effects)
            {
                if (MatchesQueuedEffect(source, effect, Trigger.CreatureDies, victim))
                {
                    events += ForecastEffect(source, effect, pilot == this, additionalCasts, countDraws, excluded: victim, fromDeath: true);
                    if (_models.HasForecastDeathTokens)
                    {
                        events += ForecastEffectTokenBatch(effect, source, additionalCasts, countDraws, pilot, excluded: victim);
                    }
                }
            }
        }

        return events;
    }

    /// <summary>Counts simultaneous deaths, excluding each subject from its own other-creature triggers.</summary>
    private GoldfishCastForecast.Events ForecastSimultaneousDeaths(IReadOnlyList<Permanent> victims, GoldfishPlayer pilot,
        int additionalCasts, bool countDraws)
    {
        GoldfishCastForecast.Events events = default;
        foreach (Permanent source in Board)
        {
            if (source.Removed || !CanQueueFrom(source, Trigger.CreatureDies))
            {
                continue;
            }

            foreach (Effect effect in source.Card.Effects)
            {
                bool dies = victims.Contains(source);
                if (MatchesQueuedEffect(source, effect, Trigger.CreatureDies, dies && effect.Kind == EffectKind.Afterlife ? source : null))
                {
                    int observed = effect.Kind == EffectKind.Afterlife ? 1
                        : effect.Trigger == Trigger.OtherCreatureDies && dies ? victims.Count - 1 : victims.Count;
                    events += observed * ForecastEffect(source, effect, pilot == this, additionalCasts, countDraws, excludedBatch: victims, fromDeath: true);
                    if (_models.HasForecastDeathTokens && observed > 0)
                    {
                        events += observed * ForecastEffectTokenBatch(effect, source, additionalCasts, countDraws, pilot, excludedBatch: victims);
                    }
                }
            }
        }

        return events;
    }
}
