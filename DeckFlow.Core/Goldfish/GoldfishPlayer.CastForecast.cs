using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    /// <summary>Whether this deck can drain a rival after gaining life.</summary>
    internal bool ForecastsLifeGainReaction => _models.HasForecastLifeGainReaction;

    /// <summary>Full forecast of the pilot's current cast, retained until its resolution finishes.</summary>
    private int _resolvingCastLifeLoss;

    /// <summary>Checks whether an optional life payment leaves room for both draw reactions and the current cast.</summary>
    internal bool CanPayForLifeDraw(int amount)
    {
        if (!CanDrawWithLife(amount))
        {
            return false;
        }

        int drawLoss = GoldfishCastForecast.ImmediateDrawLoss(this, amount);
        return drawLoss == 0 || Driver.Life - amount - drawLoss > _resolvingCastLifeLoss;
    }

    /// <summary>Retains a pre-resolution life forecast for decks with optional life payments.</summary>
    internal CastLifeScope RetainCastLifeLoss(int id, TableRemoval.Target target = default, bool fromTop = false,
        int walkingBallistaX = 1, bool removalMode = false, int extraLoss = 0)
    {
        if (!_models.HasOptionalLifeDraw)
        {
            return default;
        }

        var scope = new CastLifeScope(this);
        // Why: An optional payment may spend the paired gain, so the retained forecast cannot credit it too.
        _resolvingCastLifeLoss = GoldfishCastForecast.LifeLoss(this, id, target,
            removalMode: removalMode, fromTop: fromTop, walkingBallistaX: walkingBallistaX, creditPairedGains: false)
            + extraLoss;
        return scope;
    }

    /// <summary>Restores the enclosing cast forecast after a nested cast resolves.</summary>
    internal readonly struct CastLifeScope(GoldfishPlayer player) : IDisposable
    {
        private readonly GoldfishPlayer? _player = player;
        private readonly int _previousLoss = player._resolvingCastLifeLoss;

        /// <summary>Restores the previous forecast when this scope retained one.</summary>
        public void Dispose()
        {
            if (_player is not null)
            {
                _player._resolvingCastLifeLoss = _previousLoss;
            }
        }
    }

    /// <summary>Whether this deck can drain a rival after drawing its own card.</summary>
    internal bool ForecastsGiftDrawReaction => _models.HasForecastGiftDrawReaction;

    /// <summary>Counts rival listeners for each search made by the spell or its entry ability.</summary>
    internal GoldfishCastForecast.Events ForecastSearchReactions(GoldfishCard spell, int copies)
    {
        if (Driver is not TableGame.Seat { Game.HasOpponentSearchEvents: true } caster)
        {
            return default;
        }

        bool searches = spell.Search is { } tutor
            ? GoldfishEffects.Matches(tutor.Trigger, Trigger.Resolution)
                && (tutor.MinimumCharge <= 0 || (spell.Station is not null
                    && GoldfishStation.EntryCharge(this, spell) >= tutor.MinimumCharge))
            : spell.LandsToBattlefield + spell.LandsToHand > 0
                || spell.Name is "Beseech the Mirror" or "Finale of Devastation" or "Nature's Rhythm";
        int searchCount = searches ? 1 + copies : 0;
        if (SpockEntrySearch(spell.Name) is not null)
        {
            searchCount++;
        }

        if (searchCount == 0)
        {
            return default;
        }

        GoldfishCastForecast.Events events = default;
        foreach (TableGame.Seat rival in caster.Game.Seats)
        {
            if (rival != caster && rival.Loss is null && rival.Player._models.HasOpponentSearchEvents)
            {
                events += rival.Player.ForecastQueuedEvent(Trigger.OpponentSearches, own: false);
            }
        }

        return searchCount * events;
    }

    /// <summary>Counts one discard batch per affected hand for each forced discard effect.</summary>
    internal GoldfishCastForecast.Events ForecastForcedDiscards(GoldfishCard spell, bool commander, int copies, int id,
        int additionalCasts, bool countDraws, int priorCastDraws)
    {
        if (Driver is not TableGame.Seat { Game.HasForecastDiscardDrains: true } caster)
        {
            return default;
        }

        if (spell.Name == "Chain of Smog")
        {
            return ForecastChainOfSmog(caster, id, additionalCasts, countDraws, priorCastDraws);
        }

        Span<int> discarded = stackalloc int[TableSimulator.SeatCount];
        discarded.Clear();
        int? entryCharge = null;
        GoldfishCastForecast.Events events = default;
        for (int copy = 0; copy <= copies; copy++)
        {
            foreach (Effect effect in spell.Effects)
            {
                if (effect.Kind != EffectKind.OpponentsDiscard || !ForecastEffectApplies(spell, effect, commander, ref entryCharge))
                {
                    continue;
                }

                int amount = MaximumEventAmount(null, effect, additionalCasts);
                foreach (TableGame.Seat rival in caster.Game.Seats)
                {
                    if (rival == caster || rival.Loss is not null)
                    {
                        continue;
                    }

                    int count = Math.Min(amount, rival.Player.Hand.Count - discarded[rival.Position]);
                    discarded[rival.Position] += count;
                    events += ForecastForcedDiscardBatch(caster, rival, count);
                }
            }
        }

        return events;
    }

    /// <summary>Counts Chain of Smog's chosen discard batch, allowing cast draws to enable its self-target mode.</summary>
    private GoldfishCastForecast.Events ForecastChainOfSmog(TableGame.Seat caster, int id, int additionalCasts,
        bool countDraws, int priorCastDraws)
    {
        int hand = Hand.Count - (id >= 0 && Hand.Contains(id) ? 1 : 0);
        bool canTargetSelf = _tracksDescend && !HasDescendEight;
        if (canTargetSelf && hand >= 2)
        {
            return ForecastForcedDiscardBatch(caster, caster, 2) + ForecastDiscard(2, own: true, additionalCasts, countDraws);
        }

        var rival = LiveRivals().MaxBy(seat => seat.Player.Hand.Count);
        var events = rival is null ? default : ForecastForcedDiscardBatch(caster, rival, Math.Min(2, rival.Player.Hand.Count));
        if (canTargetSelf && hand + priorCastDraws >= 2)
        {
            var self = ForecastForcedDiscardBatch(caster, caster, 2) + ForecastDiscard(2, own: true, additionalCasts, countDraws);
            return new(Math.Max(events.Loss, self.Loss), self.Draws);
        }

        return events;
    }

    /// <summary>Counts rival per-card and batch listeners from a single nonempty discard.</summary>
    private static GoldfishCastForecast.Events ForecastForcedDiscardBatch(TableGame.Seat caster, TableGame.Seat discarder, int count)
    {
        GoldfishCastForecast.Events events = default;
        if (count > 0)
        {
            foreach (TableGame.Seat rival in caster.Game.Seats)
            {
                if (rival != caster && rival.Loss is null && rival.Player.ForecastsRivalDiscardDrain)
                {
                    events += rival.Player.ForecastDiscard(count, own: false, rivalOwnDiscard: rival == discarder);
                }
            }
        }

        return events;
    }

    /// <summary>Counts a rival effect's direct drain and one round of reactions to its life gain.</summary>
    private int ForecastRivalEffect(Permanent source, Effect effect, int additionalCasts,
        TableRemoval.Interaction swept, Permanent? excluded, IReadOnlyList<Permanent>? excludedBatch, bool fromDeath)
    {
        bool drains = effect.Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss;
        int loss = drains ? MaximumEventAmount(source, effect, additionalCasts) : 0;
        if (!ForecastsLifeGainReaction)
        {
            return loss;
        }

        int gain = effect.Kind == EffectKind.LifeGain ? MaximumEventAmount(source, effect, additionalCasts)
            : effect.GainLifeLost ? loss * (effect.Kind == EffectKind.OpponentLifeLoss ? LiveRivals().Count() : 1)
            : effect.DrainLifeGain;
        return loss + ForecastLifeGain(gain, swept, excluded, excludedBatch, fromDeath);
    }

    /// <summary>Counts the loss from a single gain, excluding listeners removed before it resolves.</summary>
    internal int ForecastLifeGain(int amount, TableRemoval.Interaction swept = default, Permanent? excluded = null,
        IReadOnlyList<Permanent>? excludedBatch = null, bool fromDeath = false)
    {
        if (amount <= 0 || !ForecastsLifeGainReaction || _triggers is null || Driver.Finished)
        {
            return 0;
        }

        int loss = 0;
        foreach (Permanent source in Board)
        {
            if (source.Removed || !CanQueueFrom(source, Trigger.LifeGained))
            {
                continue;
            }

            bool returns = fromDeath && source.Creature && source.Id >= CommanderCount && source.Card.Name == "Enduring Tenacity";
            if (!returns && (source == excluded || excludedBatch?.Contains(source) == true
                || (swept.Kind == TableRemoval.Kind.Sweep && Driver is TableGame.Seat seat && swept.Matches(seat, source))))
            {
                continue;
            }

            foreach (Effect effect in source.Card.Effects)
            {
                if (effect.Kind is (EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss)
                    && MatchesQueuedEffect(source, effect, Trigger.LifeGained))
                {
                    loss += effect.AmountFromLifeEvent ? amount : MaximumEventAmount(source, effect, 0);
                }
            }
        }

        return loss;
    }

    /// <summary>Counts the chosen gift recipient's own draws and draw reactions.</summary>
    internal int ForecastGiftDraws(GoldfishCard card)
    {
        if (Driver is not TableGame.Seat caster || !caster.Game.HasForecastGiftDrawReactions || card.Name != "Dawn's Truce"
            || DawnsTruceRecipient()?.Player is not { ForecastsGiftDrawReaction: true } rival)
        {
            return 0;
        }

        return rival.Library.Length == 0 ? 0
            : rival.ForecastQueuedEvent(rival._cardsDrawn == 1 ? Trigger.SecondCardDrawn : Trigger.CardDrawn, own: false).Loss;
    }
}
