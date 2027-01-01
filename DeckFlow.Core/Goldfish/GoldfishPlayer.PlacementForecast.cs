using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    /// <summary>Whether this deck can drain a rival on a creature entry it observes.</summary>
    internal bool ForecastsRivalEntry => _models.HasForecastRivalEntryReaction;

    /// <summary>Whether tokens can cause life loss or draws through entry listeners.</summary>
    private bool ForecastsTokenPlacements => _models.HasForecastCreatureEntryEvents || HasTokenBatchEvents || _hasAnyTokenEvents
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

    /// <summary>Counts the body's entry, fetched permanents, token batches, and landfall caused by resolution.</summary>
    internal GoldfishCastForecast.Events ForecastPlacement(GoldfishCard card, bool commander, int copies, int id,
        int additionalCasts, bool countDraws, int priorDraws) =>
        ForecastPlacement(card, commander, copies, id, additionalCasts, countDraws, priorDraws, includeSearches: true);

    private GoldfishCastForecast.Events ForecastPlacement(GoldfishCard card, bool commander, int copies, int id,
        int additionalCasts, bool countDraws, int priorDraws, bool includeSearches,
        TableRemoval.Interaction swept = default, Permanent? excluded = null)
    {
        var seat = Driver as TableGame.Seat;
        bool entries = ForecastsTokenPlacements || seat?.Game.HasForecastLifeGainReactions == true;
        bool landfall = _models.HasForecastLandfall;
        bool discardDrains = _models.HasForecastEntryDiscards && seat?.Game.HasForecastDiscardDrains == true;
        int? entryCharge = null;
        GoldfishCastForecast.Events events = includeSearches
            && (entries || countDraws || ForecastsDeaths || _models.HasForecastEntryLifePayments || discardDrains)
            ? ForecastFetchedPermanents(card, additionalCasts, countDraws, priorDraws, ref entryCharge) : default;
        if (!entries && !landfall && !(countDraws && _models.HasForecastRevealTop))
        {
            return events;
        }

        bool gandalfInPlay = entries && (card.Name == GandalfWhite || ControlsDoctorCard(GandalfWhite));
        if (entries && EntersAsCreature(card, ref entryCharge))
        {
            bool doubled = gandalfInPlay && (card.IsLegendary || (card.Types & CardType.Artifact) != 0);
            events += ForecastCreatureEntries(1, token: false, additionalCasts, countDraws, swept: swept,
                excluded: excluded, doubled: doubled);

            if (card.Name == DoctorUrza)
            {
                events += (gandalfInPlay ? 2 : 1) * ForecastTokenBatch(1, additionalCasts, countDraws);
            }
        }
        else if (entries && card.IsPermanent && !card.IsLand && _hasAltarEntryEvents && _manualAltarMillDepth == 0)
        {
            events += ForecastQueuedEvent(Trigger.OtherPermanentEnters, own: true, additionalCasts, countDraws, swept, excluded);
        }

        if (commander && _models.HasForecastCommanderLandEntries)
        {
            events += ForecastQueuedEvent(Trigger.CommanderEntersOrAttacks, own: true, additionalCasts, countDraws, swept, excluded);
        }

        if (entries && card.Name == DoctorSmithy)
        {
            events += (gandalfInPlay ? 2 : 1) * ForecastTokenBatch(1, additionalCasts, countDraws);
        }
        if (entries && card.IsPermanent && card.IsLegendary && (card.Name == DoctorSpot || ControlsDoctorCard(DoctorSpot)))
        {
            events += (gandalfInPlay ? 2 : 1) * ForecastTokenBatch(0, additionalCasts, countDraws);
        }

        if (entries && card.Name == "Starscape Cleric")
        {
            events += ForecastTokenBatch(1, additionalCasts, countDraws);
        }

        int lands = landfall && includeSearches ? ForecastSearchedLands(card, ref entryCharge) : 0;
        int landBudget = Library.Length;
        int handLands = -1;
        int possibleDraws = priorDraws;
        for (int i = 0; i < card.Effects.Count; i++)
        {
            Effect effect = card.Effects[i];
            if ((!includeSearches && effect.Kind == EffectKind.ExilePermanents)
                || !ForecastEffectApplies(card, effect, commander, ref entryCharge))
            {
                continue;
            }

            int resolutions = GoldfishEffects.Matches(effect.Trigger, Trigger.Resolution) ? copies + 1 : 1;
            if (entries)
            {
                events += resolutions * ForecastEffectTokenBatch(effect, null, additionalCasts, countDraws,
                    swept: swept, excluded: excluded);
                if (effect.Kind == EffectKind.ExilePermanents)
                {
                    int maximum = resolutions * MaximumEventAmount(null, effect, additionalCasts);
                    events += ForecastRevealedCreatureEntries(maximum, additionalCasts, countDraws);
                }
            }
            if (effect.Kind == EffectKind.RevealTop)
            {
                int placed = landfall ? Policy.Search.ForecastLands(Math.Min(landBudget, 1), basicsOnly: false) : 0;
                var reveal = ForecastRevealTop(placed, additionalCasts, countDraws, swept, excluded);
                events += reveal;
                possibleDraws += Math.Max(reveal.Draws, reveal.Reveal.Draws);
                continue;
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

    /// <summary>Counts a reveal's landfall or draw outcome without inspecting the top card.</summary>
    private GoldfishCastForecast.Events ForecastRevealTop(int lands, int additionalCasts, bool countDraws,
        TableRemoval.Interaction swept, Permanent? excluded, IReadOnlyList<Permanent>? excludedBatch = null)
    {
        var draw = new GoldfishCastForecast.Events(0, countDraws ? 1 : 0);
        if (lands == 0)
        {
            return draw;
        }

        var land = ForecastQueuedEvent(Trigger.Landfall, own: true, additionalCasts, countDraws, swept, excluded,
            excludedBatch: excludedBatch);
        if (!countDraws)
        {
            return land;
        }

        return land == default ? draw : draw with { Reveal = new(1, land.Loss, land.Draws, land.TokenEntries) };
    }

    /// <summary>Counts a directly placed permanent's entry, forced discards, and Walking Ballista's immediate death.</summary>
    internal GoldfishCastForecast.Events ForecastPutPermanent(int id, int additionalCasts, bool countDraws,
        TableRemoval.Interaction swept = default, Permanent? excluded = null, int priorDraws = 0)
    {
        GoldfishCard card = Card(id);
        bool commander = IsCommander(id);
        // Stop at the fetched card's own entry. Do not follow its searches or further permanent reveals.
        var entry = GoldfishCastForecast.ResolutionEvents(this, card, commander, removalMode: false, countDraws)
            + ForecastPlacement(card, commander, copies: 0, id, additionalCasts, countDraws, priorDraws,
                includeSearches: false, swept: swept, excluded: excluded)
            + (_models.HasForecastEntryDiscards
                ? ForecastForcedDiscards(card, commander, copies: 0, id, additionalCasts, countDraws, priorCastDraws: 0)
                : default);
        if (countDraws && ForecastsOwnDrawReaction)
        {
            int tokenDraws = entry.TokenEntries > 0 ? ForecastBelladonna(entry.TokenEntries, earlierTokens: 0, swept, enteringBelladonnaTokens: 0).Draws : 0;
            int draws = Math.Min(entry.Draws + tokenDraws, Library.Length - priorDraws);
            int loss = ForecastEnteringDrawLoss(card, draws, priorDraws, additionalCasts, swept, excluded);
            entry = entry with { Loss = entry.Loss + loss };
        }

        return entry + ForecastBallistaDeath(card, countDraws, additionalCasts, walkingBallistaX: 0, swept, excluded);
    }

    private GoldfishCastForecast.Events ForecastFetchedPermanents(GoldfishCard card, int additionalCasts,
        bool countDraws, int priorDraws, ref int? entryCharge)
    {
        GoldfishCastForecast.Events events = default;
        if (card.IsHistoric && _models.HasDoctorModels && ControlsDoctorCard("Teshar, Ancestor's Apostle"))
        {
            int target = TesharTarget();
            if (target >= 0)
            {
                events = ForecastPutPermanent(target, additionalCasts, countDraws, priorDraws: priorDraws);
            }
        }

        var search = card.Search;
        if (IsDoctorBattlefieldTutor(card.Name))
        {
            // Payment and earlier resolutions can change the remaining mana before the engine chooses X.
            var worst = ForecastTutorOptions(Library, null, additionalCasts, countDraws, priorDraws);
            if (card.Name == "Finale of Devastation")
            {
                for (int i = 0; i < Graveyard.Count; i++)
                {
                    worst = BoundTutorOption(worst, Graveyard[i], null, additionalCasts, countDraws, priorDraws);
                }
            }

            return events + worst;
        }

        if (search is not { Destination: Destination.Battlefield }
            || !GoldfishEffects.Matches(search.Trigger, Trigger.Resolution)
            || (search.MinimumCharge > 0 && (entryCharge ??= GoldfishStation.EntryCharge(this, card)) < search.MinimumCharge))
        {
            return events;
        }

        if (!search.BasicLand && search.CardName is null && (priorDraws > 0 || Policy.Situation is not null))
        {
            return events + ForecastTutorOptions(Library, search, additionalCasts, countDraws, priorDraws + events.Draws);
        }

        int index = Policy.Search.ForecastTutorIndex(search);
        return index >= 0 && !Card(Library[index]).IsLand
            ? events + ForecastPutPermanent(Library[index], additionalCasts, countDraws, priorDraws: priorDraws + events.Draws) : events;
    }

    private GoldfishCastForecast.Events ForecastTutorOptions(ReadOnlySpan<int> candidates, Tutor? search,
        int additionalCasts, bool countDraws, int priorDraws)
    {
        GoldfishCastForecast.Events worst = default;
        foreach (int id in candidates)
        {
            worst = BoundTutorOption(worst, id, search, additionalCasts, countDraws, priorDraws);
        }

        return worst;
    }

    private GoldfishCastForecast.Events BoundTutorOption(GoldfishCastForecast.Events worst, int id, Tutor? search,
        int additionalCasts, bool countDraws, int priorDraws)
    {
        GoldfishCard card = Card(id);
        if (card.IsLand || (search is null ? !card.IsCreature || card.ManaValue > DoctorSearchMaxX
                : !GoldfishSearch.MatchesTutor(search, card)))
        {
            return worst;
        }

        var entry = ForecastPutPermanent(id, additionalCasts, countDraws, priorDraws: priorDraws);
        return new(Math.Max(worst.Loss, entry.Loss), Math.Max(worst.Draws, entry.Draws),
            Math.Max(worst.TokenEntries, entry.TokenEntries),
            worst.Reveal.WithCount(Math.Max(worst.Reveal.Count, entry.Reveal.Count), entry.Reveal));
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

    /// <summary>Counts one resource token batch and its entry listeners.</summary>
    internal GoldfishCastForecast.Events ForecastResourceTokenBatch(int additionalCasts, bool countDraws) =>
        HasTokenBatchEvents || _hasAnyTokenEvents ? ForecastTokenBatch(0, additionalCasts, countDraws) : default;

    /// <summary>Checks whether a listener effect can put lands onto the battlefield.</summary>
    internal static bool ForecastsListenerLands(Effect effect) => effect.LandFollowup is not null
        || effect.Kind is EffectKind.LandsFromHand or EffectKind.RevealLands or EffectKind.RevealTop or EffectKind.RevealLandOrDraw or EffectKind.ExilePermanents;

    /// <summary>Estimates how many lands a listener effect can put onto the battlefield.</summary>
    private int ForecastListenerLands(Permanent source, Effect effect, int additionalCasts)
    {
        if (effect.Kind == EffectKind.LandsFromHand || effect.LandFollowup is not null)
        {
            return Math.Min(Hand.Count + Library.Length, MaximumEventAmount(source, effect.LandFollowup ?? effect, additionalCasts));
        }

        int maximum = effect.Kind is EffectKind.RevealTop or EffectKind.RevealLandOrDraw ? 1 : MaximumEventAmount(source, effect, additionalCasts);
        return Policy.Search.ForecastLands(maximum, basicsOnly: false);
    }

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
        if (!MakesForecastTokens(effect) || (!(pilot ?? this).ForecastsTokenPlacements
            && (pilot is null || pilot == this || !_models.HasForecastRivalControlledEntry)))
        {
            return default;
        }

        int amount = MaximumEventAmount(source, effect, additionalCasts);
        if (amount <= 0 || (effect.Kind == EffectKind.Fabricate && !GoldfishEffects.FabricatesTokens(this, source)))
        {
            return default;
        }

        int creatures = effect.Kind is EffectKind.Tokens or EffectKind.Afterlife or EffectKind.Fabricate ? amount : 0;
        return ForecastTokenBatch(creatures, additionalCasts, countDraws, pilot, swept, excluded, excludedBatch,
            countListenerTokens, noncreatureTokens: creatures == 0 ? amount : 0);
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
        IReadOnlyList<Permanent>? excludedBatch = null, bool countListenerTokens = true, int noncreatureTokens = 1)
    {
        var events = ForecastCreatureEntries(creatures, token: true, additionalCasts, countDraws, pilot, swept, excluded,
            excludedBatch, countListenerTokens: countListenerTokens);
        if (pilot is not null && pilot != this)
        {
            return events;
        }

        if (countDraws && _hasAnyTokenEvents)
        {
            int extraFood = TookFoodReplacementCount;
            int tokens = (creatures > 0 ? creatures : noncreatureTokens) + extraFood;
            // Belladonna needs at most two entries. A resource-token replacement can supply the second.
            if (tokens == 1 && (creatures == 0 || extraFood > 0)
                && (CountManufactorReplacements() > 0 || CountBilboReplacements() > 0))
            {
                tokens = 2;
            }
            events = events with { TokenEntries = events.TokenEntries + tokens };
        }

        return HasTokenBatchEvents
            ? events + ForecastQueuedEvent(Trigger.TokenBatchEntered, own: true, additionalCasts, countDraws, swept, excluded,
                excludedBatch: excludedBatch)
            : events;
    }

    /// <summary>Counts pilot life loss from a creature token given to a rival by a counterspell.</summary>
    internal int ForecastCounterspellTokenLoss(GoldfishPlayer pilot) =>
        GoldfishCastForecast.IncludeDrawLoss(pilot,
            ForecastTokenBatch(1, additionalCasts: 0, countDraws: true, pilot: pilot), earlierDraws: 0).Loss;

    /// <summary>Counts Belladonna draws and those preceded by her first-resolution life gain.</summary>
    internal (int Draws, int PairedGains) ForecastBelladonna(int tokens, int earlierTokens, TableRemoval.Interaction swept,
        int enteringBelladonnaTokens)
    {
        static bool ReachesSecondResolution(int resolutions, int tokenCount) => resolutions < 2 && resolutions + tokenCount >= 2;

        int draws = ReachesSecondResolution(0, enteringBelladonnaTokens) ? 1 : 0;
        int pairedGains = draws;
        foreach (Permanent source in Board)
        {
            int resolutions = (source.LastBelladonnaTurn == Driver.Turn ? source.BelladonnaResolutions : 0) + earlierTokens;
            if (!ReachesSecondResolution(resolutions, tokens) || source.Removed
                || (swept.Kind == TableRemoval.Kind.Sweep && Driver is TableGame.Seat seat && swept.Matches(seat, source)))
            {
                continue;
            }

            foreach (Effect effect in source.Card.Effects)
            {
                if (effect.Kind == EffectKind.BelladonnaTokenEntry && CanQueueFrom(source, Trigger.AnyTokenMade)
                    && MatchesQueuedEffect(source, effect, Trigger.AnyTokenMade))
                {
                    draws++;
                    if (resolutions == 0)
                    {
                        pairedGains++;
                    }
                    break;
                }
            }
        }

        return (draws, pairedGains);
    }

    /// <summary>Counts a rival creature entry if Chaos Warp can reveal a creature after shuffling.</summary>
    private GoldfishCastForecast.Events ForecastWarpEntry(Permanent victim, GoldfishPlayer pilot, int additionalCasts, bool countDraws)
    {
        var events = ForecastCreatureEntries(1, token: false, additionalCasts, countDraws, pilot, excluded: victim);
        if (events == default)
        {
            return default;
        }

        if (victim.Id >= CommanderCount && CanRevealCreature(victim.Id))
        {
            return events;
        }

        foreach (int id in Library)
        {
            if (CanRevealCreature(id))
            {
                return events;
            }
        }

        return default;

        bool CanRevealCreature(int id)
        {
            int? charge = null;
            var card = Card(id);
            return !card.IsLand && card.IsPermanent && EntersAsCreature(card, ref charge);
        }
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
                events += ForecastQueuedEvent(Trigger.OtherNontokenCreatureEnters, own: true, additionalCasts, countDraws,
                    swept, excluded, excludedBatch: excludedBatch, countListenerTokens: countListenerTokens);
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

        int modeledLoss = token || !own ? 0 : ForecastModeledRivalEntry();
        return creatures * ((doubled ? 2 : 1) * events + new GoldfishCastForecast.Events(modeledLoss, 0));
    }

    /// <summary>Bounds land searches using the lands currently available in the library.</summary>
    private int ForecastSearchedLands(GoldfishCard card, ref int? entryCharge)
    {
        if (SpockEntrySearch(card.Name) is { PutLand: true })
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
