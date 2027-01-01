using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    /// <summary>Whether this deck can react to creature deaths.</summary>
    internal bool ForecastsDeaths => _models.HasForecastDeathEvents || _models.HasForecastDeathTokens;

    internal bool MayForecastCrewExchange => _models.HasEnterpriseC;

    /// <summary>Counts the chosen additional-cost sacrifice before the spell resolves.</summary>
    internal GoldfishCastForecast.Events ForecastSpellSacrifice(GoldfishCard card, bool countDraws, int additionalCasts,
        GoldfishCastForecast.CrewExchange? exchange)
    {
        if (!ForecastsDeaths && _rebirth is null && exchange is null)
        {
            return default;
        }

        Permanent? victim = card.Name switch
        {
            "Diabolic Intent" => IntentVictim(),
            "Culling the Weak" => CullingVictim(),
            _ => null,
        };
        return victim is null ? default : ForecastSingleDeath(victim, this, additionalCasts, countDraws, exchange);
    }

    /// <summary>Counts deaths caused by a spell resolving outside its ordinary removal interaction.</summary>
    internal GoldfishCastForecast.Events ForecastResolutionDeaths(GoldfishCard card, bool countDraws, int additionalCasts,
        int walkingBallistaX, GoldfishCastForecast.CrewExchange? exchange)
    {
        if (TableGame.IsWalkingBallista(card))
        {
            return ForecastBallistaDeath(card, countDraws, additionalCasts, walkingBallistaX);
        }

        if (Driver is not TableGame.Seat caster)
        {
            return default;
        }

        if (card.Name == EnterpriseE)
        {
            // Payment can tap creatures before the ship resolves.
            return ForecastSweepDeaths(caster, player => player.TappedCrew(player == this ? Mana.PotentialCreatureManaTaps() : null),
                additionalCasts, countDraws, exchange);
        }

        if (card.Name == Defiant)
        {
            return FindFleetTarget(damage: false) is { } target && target.Permanent.Creature
                ? target.Owner.ForecastSingleDeath(target.Permanent, this, additionalCasts, countDraws, exchange) : default;
        }

        if (card.Name != "Chandra's Ignition" || RalTarget() is not { } source)
        {
            return default;
        }

        int damage = GoldfishEffects.Power(this, source);
        if (damage <= 0)
        {
            return default;
        }

        return ForecastSweepDeaths(caster, player => player.IgnitionVictims(source, damage), additionalCasts, countDraws, exchange);
    }

    /// <summary>Forecasts sweep deaths for each eligible seat in table order.</summary>
    private GoldfishCastForecast.Events ForecastSweepDeaths(TableGame.Seat caster, Func<GoldfishPlayer, IEnumerable<Permanent>> selectVictims,
        int additionalCasts, bool countDraws, GoldfishCastForecast.CrewExchange? exchange)
    {
        GoldfishCastForecast.Events events = default;
        foreach (TableGame.Seat seat in caster.Game.Seats)
        {
            GoldfishPlayer player = seat.Player;
            if (seat.Loss is not null || (!player.ForecastsDeaths && player._rebirth is null
                && (player != this || exchange is null)))
            {
                continue;
            }

            var victims = selectVictims(player).ToArray();
            if (victims.Length > 0)
            {
                events += player.ForecastSimultaneousDeaths(victims, this, additionalCasts, countDraws, exchange);
            }
        }

        return events;
    }

    private GoldfishCastForecast.Events ForecastBallistaDeath(GoldfishCard card, bool countDraws, int additionalCasts,
        int walkingBallistaX, TableRemoval.Interaction swept = default, Permanent? excluded = null) =>
        ForecastsDeaths && Driver is TableGame.Seat && TableGame.IsWalkingBallista(card)
            && (card.Toughness ?? card.Power) + walkingBallistaX <= 0
                ? ForecastQueuedEvent(Trigger.CreatureDies, own: true, additionalCasts, countDraws, swept, excluded) : default;

    private GoldfishCastForecast.Events ForecastRebirth(Permanent victim, GoldfishPlayer pilot, int additionalCasts,
        bool countDraws, TableRemoval.Interaction swept = default)
    {
        if (!CanRebirth(victim))
        {
            return default;
        }

        return pilot == this ? ForecastPutPermanent(victim.Id, additionalCasts, countDraws, swept, excluded: victim)
            : ForecastCreatureEntries(1, token: false, additionalCasts, countDraws, pilot, swept, excluded: victim);
    }

    /// <summary>Counts the reactions to the chosen removal target and its rider.</summary>
    internal GoldfishCastForecast.Events ForecastRemoval(TableGame.Seat caster, TableRemoval.Target target, bool countDraws,
        int additionalCasts, GoldfishCastForecast.CrewExchange? exchange)
    {
        if (target.Controller is not { Loss: null } controller || target.Permanent is not { Removed: false } victim
            || (!caster.Game.HasForecastDeathReactions && !caster.Game.HasForecastLifeGainReactions
                && !caster.Game.HasAnyPlayerCreatureEntryEvents && !caster.Game.HasForecastRivalEntryReactions
                && !_models.HasForecastCreatureEntryEvents && !HasTokenBatchEvents && !controller.Player.CanRebirth(victim)
                && !(target.Removal.Rider is ("Rapid Hybridization" or "Chaos Warp")
                    && controller.Player._models.HasForecastRivalControlledEntry)
                && (exchange is null || controller != caster || victim.Card.Name != EnterpriseC)))
        {
            return default;
        }

        TableRemoval.Interaction removal = target.Removal;
        GoldfishPlayer player = controller.Player;
        if (removal.Kind != TableRemoval.Kind.Targeted || removal.Bounces || removal.Rider == "Slip Out the Back"
            || (caster != controller && TableProtection.IsActive(player, victim))
            || (removal.Fallback != TableRemoval.Modal.None && !removal.Matches(controller, victim, target.Caster)))
        {
            return default;
        }

        if (removal.Rider == "Chaos Warp")
        {
            return player != this ? player.ForecastWarpEntry(victim, this, additionalCasts, countDraws) : default;
        }

        if (removal.Exile)
        {
            return new(caster != controller && removal.ControllerGainsLifeEqualToPower && victim.Creature
                ? player.ForecastLifeGain(GoldfishEffects.Power(player, victim), excluded: victim) : 0, 0);
        }

        bool destroyed = !TableProtection.IsIndestructible(player, victim);
        var events = victim.Creature && destroyed
            ? player.ForecastSingleDeath(victim, this, additionalCasts, countDraws, exchange) : default;
        if (removal.Rider == "Rapid Hybridization")
        {
            events += player.ForecastTokenBatch(1, additionalCasts, countDraws, pilot: this, excluded: destroyed ? victim : null);
        }

        return events;
    }

    /// <summary>Counts the pilot's optional Enterprise-C exchange at the time of a non-sweep death.</summary>
    private GoldfishCastForecast.Events ForecastDeathExchange(Permanent victim, GoldfishPlayer pilot,
        GoldfishCastForecast.CrewExchange? exchange, int additionalCasts, bool countDraws) =>
        pilot == this && exchange is { } hand && victim.Card.Name == EnterpriseC
            ? GoldfishCastForecast.HandExchangeEvents(this, victim.Card, hand.CastId, hand.EarlierDraws,
                hand.DrawsBefore, additionalCasts, countDraws) : default;

    /// <summary>Checks whether a planned sacrifice leaves a creature token under this player's control.</summary>
    private bool ForecastsCreatureTokenFromSacrifices(ReadOnlySpan<Permanent> victims)
    {
        for (int index = 0; index < victims.Length; index++)
        {
            Permanent victim = victims[index];
            foreach (Permanent source in Board)
            {
                if (source.Removed || WasSacrificed(source, victims[..index]) || !CanQueueFrom(source, Trigger.CreatureDies))
                {
                    continue;
                }

                foreach (Effect effect in source.Card.Effects)
                {
                    if (effect.Amount > 0 && effect.Kind is (EffectKind.Afterlife or EffectKind.Tokens)
                        && MatchesQueuedEffect(source, effect, Trigger.CreatureDies, victim))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Counts listeners when a single creature dies, including listeners on that creature.</summary>
    private GoldfishCastForecast.Events ForecastSingleDeath(Permanent victim, GoldfishPlayer pilot, int additionalCasts,
        bool countDraws, GoldfishCastForecast.CrewExchange? exchange)
    {
        var events = ForecastRebirth(victim, pilot, additionalCasts, countDraws)
            + ForecastDeathExchange(victim, pilot, exchange, additionalCasts, countDraws);
        if (!ForecastsDeaths || _triggers is null)
        {
            return events;
        }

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
        int additionalCasts, bool countDraws, GoldfishCastForecast.CrewExchange? exchange)
    {
        GoldfishCastForecast.Events events = _rebirth is { } rebirth && victims.Contains(rebirth)
            ? ForecastRebirth(rebirth, pilot, additionalCasts, countDraws) : default;
        if (exchange is not null && pilot == this)
        {
            foreach (Permanent victim in victims)
            {
                events += ForecastDeathExchange(victim, pilot, exchange, additionalCasts, countDraws);
            }
        }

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
