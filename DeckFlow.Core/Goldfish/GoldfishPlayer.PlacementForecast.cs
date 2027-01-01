using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    /// <summary>Whether this deck can drain a rival on a creature entry it observes.</summary>
    internal bool ForecastsRivalEntry => _models.HasForecastRivalEntryReaction;

    /// <summary>Whether tokens can cause life loss or draws through entry listeners.</summary>
    private bool ForecastsTokenPlacements => _models.HasForecastCreatureEntryEvents || HasTokenBatchEvents
        || Driver is TableGame.Seat { Game.HasForecastRivalEntryReactions: true };

    /// <summary>Recognizes effects that make a batch of tokens.</summary>
    internal static bool MakesForecastTokens(Effect effect) =>
        effect.Kind is EffectKind.Tokens or EffectKind.Afterlife or EffectKind.Fabricate or EffectKind.Treasure
            or EffectKind.Food or EffectKind.Blood or EffectKind.Investigate or EffectKind.ChooseClueFoodTreasure;

    /// <summary>Checks the same entry and resolution timing used by the direct forecast.</summary>
    internal bool ForecastEffectApplies(GoldfishCard card, Effect effect, bool commander, ref int? entryCharge) =>
        (!effect.RequiresDescendEight || HasDescendEight)
        && (card.IsPermanent ? FiresOnEntry(card, effect, ref entryCharge, commander)
            : GoldfishEffects.Matches(effect.Trigger, Trigger.Resolution)
                && card.TableInteraction.Fallback == TableRemoval.Modal.None
                && ForecastEntryChargeMeetsMinimum(card, effect, ref entryCharge));

    /// <summary>Counts the body's entry, token batches, and landfall caused by resolution.</summary>
    internal GoldfishCastForecast.Events ForecastPlacement(GoldfishCard card, bool commander, int copies, int id,
        int additionalCasts, bool countDraws, int priorDraws)
    {
        var seat = Driver as TableGame.Seat;
        bool entries = ForecastsTokenPlacements || seat?.Game.HasForecastLifeGainReactions == true;
        bool landfall = _models.HasForecastLandfall;
        if (!entries && !landfall)
        {
            return default;
        }

        bool gandalfInPlay = entries && (card.Name == GandalfWhite || ControlsDoctorCard(GandalfWhite));
        int? entryCharge = null;
        GoldfishCastForecast.Events events = default;
        if (entries && EntersAsCreature(card, ref entryCharge))
        {
            bool doubled = gandalfInPlay && (card.IsLegendary || (card.Types & CardType.Artifact) != 0);
            events += ForecastCreatureEntries(1, token: false, additionalCasts, countDraws, doubled: doubled);

            if (card.Name == DoctorUrza)
            {
                events += (gandalfInPlay ? 2 : 1) * ForecastTokenBatch(1, additionalCasts, countDraws);
            }
        }
        if (entries && card.Name == DoctorSmithy)
        {
            events += (gandalfInPlay ? 2 : 1) * ForecastTokenBatch(1, additionalCasts, countDraws);
        }
        if (entries && card.IsPermanent && card.IsLegendary && (card.Name == DoctorSpot || ControlsDoctorCard(DoctorSpot)))
        {
            events += ForecastTokenBatch(0, additionalCasts, countDraws);
        }

        if (entries && card.Name == "Starscape Cleric")
        {
            events += ForecastTokenBatch(1, additionalCasts, countDraws);
        }

        int lands = landfall ? ForecastSearchedLands(card, ref entryCharge) : 0;
        int landBudget = Library.Length;
        int handLands = -1;
        int possibleDraws = priorDraws;
        foreach (Effect effect in card.Effects)
        {
            if (!ForecastEffectApplies(card, effect, commander, ref entryCharge))
            {
                continue;
            }

            int resolutions = GoldfishEffects.Matches(effect.Trigger, Trigger.Resolution) ? copies + 1 : 1;
            if (entries)
            {
                events += resolutions * ForecastEffectTokenBatch(effect, null, additionalCasts, countDraws);
                if (effect.Kind == EffectKind.ExilePermanents)
                {
                    int maximum = resolutions * MaximumEventAmount(null, effect, additionalCasts);
                    events += ForecastRevealedCreatureEntries(maximum, additionalCasts, countDraws);
                }
            }
            if (!landfall)
            {
                continue;
            }

            int amount = MaximumEventAmount(null, effect, additionalCasts);
            if (effect.Kind == EffectKind.LandsFromHand)
            {
                if (handLands < 0)
                {
                    handLands = Hand.Count(handId => handId != id && Card(handId).IsLand);
                    handLands += Math.Min(Library.Length, possibleDraws);
                    possibleDraws = 0;
                }
                int drawnLands = Math.Min(Library.Length, possibleDraws);
                possibleDraws = 0;
                int placed = Math.Min(handLands + drawnLands, resolutions * amount);
                handLands += drawnLands;
                handLands -= placed;
                lands += placed;
            }
            else if (effect.Kind is EffectKind.RevealLands or EffectKind.RevealLandOrDraw or EffectKind.ExilePermanents)
            {
                int maximum = Math.Min(landBudget, resolutions * (effect.Kind == EffectKind.RevealLandOrDraw ? 1 : amount));
                int placed = Policy.Search.ForecastLands(maximum, basicsOnly: false);
                landBudget -= placed;
                lands += placed;
            }
            else
            {
                possibleDraws += resolutions * ForecastDrawAmount(effect, amount);
            }
        }

        return events + lands * (landfall
            ? ForecastQueuedEvent(Trigger.Landfall, own: true, additionalCasts, countDraws) : default);
    }

    /// <summary>Counts rival Counsel life-gain reactions to one nontoken creature entry.</summary>
    private int ForecastModeledRivalEntry()
    {
        if (Driver is not TableGame.Seat caster || !caster.Game.HasForecastLifeGainReactions)
        {
            return 0;
        }

        int loss = 0;
        foreach (TableGame.Seat rival in caster.Game.Seats)
        {
            GoldfishPlayer player = rival.Player;
            if (rival != caster && rival.Loss is null && player.ForecastsLifeGainReaction && player._models.HasCounselModels)
            {
                if (player.ControlsCounsel("Authority of the Consuls"))
                {
                    loss += player.ForecastLifeGain(1);
                }
                if (player.ControlsCounsel("Soul's Attendant"))
                {
                    loss += player.ForecastLifeGain(1);
                }
            }
        }

        return loss;
    }

    /// <summary>Counts the Treasure batch made when Lotho charges for the second spell.</summary>
    internal GoldfishCastForecast.Events ForecastLothoBatch(int additionalCasts, bool countDraws) =>
        HasTokenBatchEvents ? ForecastTokenBatch(0, additionalCasts, countDraws) : default;

    /// <summary>Counts land follow-ups and potential draws from a cast listener.</summary>
    private void CountCastLandFollowups(Effect effect, Permanent source, int additionalCasts, int repetitions, bool countDraws,
        ref int landFollowups, ref int uncountedDraws)
    {
        if (!_models.HasForecastLandfall || (effect.RequiresDescendEight && !HasDescendEight))
        {
            return;
        }

        Effect? lands = effect.Kind == EffectKind.LandsFromHand ? effect : effect.LandFollowup;
        if (lands is not null)
        {
            landFollowups += repetitions * MaximumEventAmount(source, lands, additionalCasts);
        }
        if (!countDraws)
        {
            uncountedDraws += repetitions * ForecastDrawAmount(effect, MaximumEventAmount(source, effect, additionalCasts));
        }
    }

    /// <summary>Counts landfall from cast listeners up to the lands that can be in hand.</summary>
    private GoldfishCastForecast.Events ForecastCastLandfall(int followups, int draws, int additionalCasts, bool countDraws)
    {
        if (followups <= 0)
        {
            return default;
        }

        int lands = Hand.Count(id => Card(id).IsLand);
        if (lands < followups && draws > 0)
        {
            foreach (int id in Library)
            {
                if (Card(id).IsLand)
                {
                    lands++;
                    if (--draws == 0 || lands == followups)
                    {
                        break;
                    }
                }
            }
        }

        return Math.Min(lands, followups) * ForecastQueuedEvent(Trigger.Landfall, own: true, additionalCasts, countDraws);
    }

    /// <summary>Counts direct cast reactions and entries from tokens they create.</summary>
    private GoldfishCastForecast.Events ForecastCastEffect(Permanent source, Effect effect, int additionalCasts,
        bool countDraws, bool countTokens)
    {
        var events = ForecastEffect(source, effect, own: true, additionalCasts, countDraws);
        return countTokens ? events + ForecastEffectTokenBatch(effect, source, additionalCasts, countDraws) : events;
    }

    /// <summary>Counts one batch of tokens made by a modeled effect.</summary>
    private GoldfishCastForecast.Events ForecastEffectTokenBatch(Effect effect, Permanent? source, int additionalCasts, bool countDraws,
        GoldfishPlayer? pilot = null, TableRemoval.Interaction swept = default, Permanent? excluded = null,
        IReadOnlyList<Permanent>? excludedBatch = null, bool countListenerTokens = true)
    {
        if (!MakesForecastTokens(effect) || !(pilot ?? this).ForecastsTokenPlacements)
        {
            return default;
        }

        int amount = MaximumEventAmount(source, effect, additionalCasts);
        if (amount <= 0 || (effect.Kind == EffectKind.Fabricate && !GoldfishEffects.FabricatesTokens(this, source)))
        {
            return default;
        }

        int creatures = effect.Kind is EffectKind.Tokens or EffectKind.Afterlife or EffectKind.Fabricate ? amount : 0;
        return ForecastTokenBatch(creatures, additionalCasts, countDraws, pilot, swept, excluded, excludedBatch, countListenerTokens);
    }

    /// <summary>Bounds creatures deployed directly by the reveal using the available library cards.</summary>
    private GoldfishCastForecast.Events ForecastRevealedCreatureEntries(int maximum, int additionalCasts, bool countDraws)
    {
        int creatures = 0;
        if (maximum > 0)
        {
            foreach (int id in Library)
            {
                int? charge = null;
                GoldfishCard card = Card(id);
                if (!card.IsLand && card.IsPermanent && EntersAsCreature(card, ref charge) && ++creatures == maximum)
                {
                    break;
                }
            }
        }

        return ForecastCreatureEntries(creatures, token: false, additionalCasts, countDraws);
    }

    /// <summary>Counts a token batch independently of the number of tokens or replacement Food.</summary>
    private GoldfishCastForecast.Events ForecastTokenBatch(int creatures, int additionalCasts, bool countDraws,
        GoldfishPlayer? pilot = null, TableRemoval.Interaction swept = default, Permanent? excluded = null,
        IReadOnlyList<Permanent>? excludedBatch = null, bool countListenerTokens = true)
    {
        var events = ForecastCreatureEntries(creatures, token: true, additionalCasts, countDraws, pilot, swept, excluded,
            excludedBatch, countListenerTokens: countListenerTokens);
        return (pilot is null || pilot == this) && HasTokenBatchEvents
            ? events + ForecastQueuedEvent(Trigger.TokenBatchEntered, own: true, additionalCasts, countDraws, swept, excluded,
                excludedBatch: excludedBatch)
            : events;
    }

    /// <summary>Counts the controller's entry listeners and living rivals that watch every player.</summary>
    private GoldfishCastForecast.Events ForecastCreatureEntries(int creatures, bool token, int additionalCasts, bool countDraws,
        GoldfishPlayer? pilot = null, TableRemoval.Interaction swept = default, Permanent? excluded = null,
        IReadOnlyList<Permanent>? excludedBatch = null, bool doubled = false, bool countListenerTokens = true)
    {
        pilot ??= this;
        bool own = pilot == this;
        if (creatures <= 0)
        {
            return default;
        }

        GoldfishCastForecast.Events events = default;
        if (own ? _models.HasForecastCreatureEntryEvents : _models.HasForecastRivalControlledEntry)
        {
            events = ForecastQueuedEvent(Trigger.CreatureEnters, own, additionalCasts, countDraws, swept, excluded,
                excludedBatch: excludedBatch, countListenerTokens: countListenerTokens);
            if (own && !token && _hasNontokenCreatureEntryEvents)
            {
                events += ForecastQueuedEvent(Trigger.OtherNontokenCreatureEnters, own: true, additionalCasts, countDraws, countListenerTokens: countListenerTokens);
            }
            if (own && _hasAltarEntryEvents && _manualAltarMillDepth == 0)
            {
                events += ForecastQueuedEvent(Trigger.OtherPermanentEnters, own: true, additionalCasts, countDraws, swept, excluded,
                    excludedBatch: excludedBatch, countListenerTokens: countListenerTokens);
            }
        }

        if (Driver is TableGame.Seat controller && controller.Game.HasAnyPlayerCreatureEntryEvents)
        {
            foreach (TableGame.Seat rival in controller.Game.Seats)
            {
                if (rival == controller || rival.Loss is not null)
                {
                    continue;
                }

                bool acting = rival.Player == pilot;
                if (acting ? rival.Player._models.HasForecastCreatureEntryEvents : rival.Player.ForecastsRivalEntry)
                {
                    events += rival.Player.ForecastQueuedEvent(Trigger.CreatureEnters, acting, additionalCasts,
                        countDraws && acting, swept, watchesEveryPlayerOnly: true, countListenerTokens: countListenerTokens);
                }
            }
        }

        int modeledLoss = token ? 0 : ForecastModeledRivalEntry();
        return creatures * ((doubled ? 2 : 1) * events + new GoldfishCastForecast.Events(modeledLoss, 0));
    }

    /// <summary>Bounds land searches using the lands currently available in the library.</summary>
    private int ForecastSearchedLands(GoldfishCard card, ref int? entryCharge)
    {
        if (card.Name == "Genesis Device")
        {
            return Policy.Search.ForecastLands(1, basicsOnly: true);
        }
        if (card.Search is { Destination: Destination.Battlefield } search)
        {
            return GoldfishEffects.Matches(search.Trigger, Trigger.Resolution)
                && (search.MinimumCharge == 0 || (entryCharge ??= GoldfishStation.EntryCharge(this, card)) >= search.MinimumCharge)
                ? Policy.Search.ForecastTutorLand(search) : 0;
        }

        return Policy.Search.ForecastLands(card.LandsToBattlefield, card.SearchesBasicLandsOnly, card.SearchedLandTypes);
    }
}
