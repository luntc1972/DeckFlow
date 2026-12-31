using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Dispatches battlefield and turn events and resolves their modeled effects.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly GoldfishTriggerQueue? _triggers;
    private int _chargeEventTurn;
    private readonly bool _hasAdditionalLands;
    private int _cardsDrawn;
    private readonly bool _hasTokenEvents;
    private readonly bool _hasAnyTokenEvents;
    private readonly bool _hasLegendaryCastEvents;

    internal bool HasTokenBatchEvents { get; }
    private readonly bool _hasNontokenCreatureEntryEvents;
    private readonly bool _hasHistoricCastEvents;
    internal bool HasOpponentCastEvents { get; }

    internal bool HasOpponentDrawEvents { get; }

    internal bool BatchDeaths { get; }
    internal bool HasActivations { get; }

    /// <summary>Resets the trigger queue's event budget for the new turn.</summary>
    internal void BeginTriggerTurn()
    {
        _triggers?.BeginTurn();
        BeginTurnState();
    }

    /// <summary>Initializes turn-scoped counters and permission tracking.</summary>
    internal void BeginTurnState()
    {
        if (_hasFirstChargeEvents)
        {
            _chargeEventTurn++;
        }
        _playableExile?.Clear();
        _cardsDrawn = 0;
        SpellsCastThisTurn = 0;
        NoncreatureSpellsCastThisTurn = 0;
        NonartifactSpellsCastThisTurn = 0;
    }

    /// <summary>Visits the living opponents of the drawing seat in card-model order.</summary>
    private void DispatchOpponentDrawRules(int count, bool second)
    {
        if (Driver is not TableGame.Seat self || !self.Game.HasOpponentDrawRules)
        {
            return;
        }

        foreach (var rival in self.Game.Seats)
        {
            if (rival != self && rival.Loss is null)
            {
                rival.Player.ResolveOpponentDrawRules(self, count, second);
            }
        }
    }

    /// <summary>Resolves second-draw rules first, then rules for each card already drawn.</summary>
    private void ResolveOpponentDrawRules(TableGame.Seat drawer, int count, bool second)
    {
        if (second && _models.HasOpponentSecondDrawRules)
        {
            _triggers!.ResolveOpponentEvent(this, Trigger.OpponentSecondDraw, drawer.Position);
        }
        if (_models.HasOpponentDrawRules)
        {
            var queue = _triggers!;
            // Every card already drawn can trigger a reaction even after the drawer loses.
            for (int i = 0; i < count && !Driver.Finished && queue.HasRoom; i++)
            {
                queue.ResolveOpponentEvent(this, Trigger.OpponentDraws, drawer.Position);
            }
        }
    }

    /// <summary>Queues eligible battlefield listeners for the given event and context.</summary>
    internal void QueueTrigger(Trigger trigger, Permanent? subject = null, int amount = 0, GoldfishTokenType? tokenType = null,
        int? casterPosition = null, Permanent? skipSource = null, bool watchesEveryPlayerOnly = false)
    {
        if (_triggers is null || Driver.Finished || !_triggers.BeginEvent())
        {
            return;
        }

        foreach (Permanent source in _investigationSnapshot?.Listeners ?? Board)
        {
            if (source != skipSource)
            {
                QueueListener(source, trigger, subject, amount, tokenType, casterPosition, watchesEveryPlayerOnly);
            }
        }
    }

    /// <summary>Queues effects that watch an upkeep, end step, or creature entry on a rival's side of the table.</summary>
    private static void QueueRivalTriggers(TableGame.Seat origin, Trigger trigger, Permanent? subject = null)
    {
        foreach (TableGame.Seat rival in origin.Game.Seats)
        {
            GoldfishDeckFacts facts = rival.Player._models;
            bool watches = trigger switch
            {
                Trigger.TurnStart => facts.HasAnyPlayerUpkeepEvents,
                Trigger.EndStep => facts.HasAnyPlayerEndStepEvents,
                _ => facts.HasAnyPlayerCreatureEntryEvents,
            };
            if (rival != origin && watches)
            {
                rival.Player.QueueTrigger(trigger, subject, watchesEveryPlayerOnly: true);
            }
        }
    }

    /// <summary>Notifies the supported listeners when counters are placed on a creature.</summary>
    internal void NotifyPowerCountersAdded(Permanent source, int amount, bool resolve)
    {
        if (_triggers is null || Driver.Finished || source.Removed
            || !source.Card.Effects.Any(effect => effect.Trigger == Trigger.SelfCountersAdded)
            || !Board.Contains(source) || !_triggers.BeginEvent())
        {
            return;
        }

        QueueListener(source, Trigger.SelfCountersAdded, source, amount);
        if (resolve)
        {
            ResolveTriggers();
        }
    }

    /// <summary>Matches a single source's effects to the event and queues their resolution context.</summary>
    private void QueueListener(Permanent source, Trigger trigger, Permanent? subject, int amount = 0,
        GoldfishTokenType? tokenType = null, int? casterPosition = null, bool watchesEveryPlayerOnly = false)
    {
        if (!CanQueueFrom(source, trigger))
        {
            return;
        }

        for (int index = 0; index < source.Card.Effects.Count; index++)
        {
            Effect effect = source.Card.Effects[index];
            if (MatchesQueuedEffect(source, effect, trigger, subject, tokenType, watchesEveryPlayerOnly))
            {
                if (effect.Trigger == Trigger.HistoricCastOnceEachTurn)
                {
                    if (source.LastHistoricCastTurn == Driver.Turn)
                    {
                        continue;
                    }

                    source.LastHistoricCastTurn = Driver.Turn;
                }

                Permanent? target = subject;
                if (effect.Kind is EffectKind.OtherCreatureCounter or EffectKind.TargetCreatureCounter)
                {
                    target = PickCounterTarget(source, another: effect.Kind == EffectKind.OtherCreatureCounter);
                    if (target is null)
                    {
                        continue;
                    }
                }

                if (effect.Kind == EffectKind.MarthaClueEvasion)
                {
                    target = PickMarthaCombatTarget(source);
                }

                if (effect.Kind != EffectKind.Evolve || GoldfishCounterEngineCards.CanEvolve(this, source, subject))
                {
                    int? targetPosition = effect.Trigger == Trigger.OwnCardDiscarded && effect.Kind == EffectKind.TargetOpponentLifeLoss
                        ? Driver.DiscardDamageTarget()
                        : casterPosition;
                    _triggers!.Enqueue(this, source, index, target, amount, targetPosition);
                }
            }
        }
    }

    /// <summary>Checks whether this event can use the permanent's current face as a listener.</summary>
    private static bool CanQueueFrom(Permanent source, Trigger trigger) =>
        // A modal card played as a land still carries its nonland front face's effects.
        !source.Land || (source.Card.IsLand && trigger is (Trigger.OpponentDraws or Trigger.OpponentSecondDraw
            or Trigger.OpponentNoncreatureCast or Trigger.OpponentSearches));

    /// <summary>Applies the trigger queue's matching and activation rules to a listener effect.</summary>
    private bool MatchesQueuedEffect(Permanent source, Effect effect, Trigger trigger, Permanent? subject = null,
        GoldfishTokenType? tokenType = null, bool watchesEveryPlayerOnly = false)
    {
        if ((effect.RequiresDescendEight && !HasDescendEight)
            || (effect.Kind == EffectKind.Afterlife && source != subject)
            || (effect.Trigger == Trigger.OtherNontokenCreatureEnters && source == subject))
        {
            return false;
        }

        bool matches = GoldfishEffects.Matches(effect.Trigger, trigger)
            || (effect.Trigger, trigger) is
                (Trigger.TokenSacrificed, Trigger.ClueSacrificed)
                or (Trigger.CardDrawn, Trigger.SecondCardDrawn)
                or (Trigger.SpellCast, Trigger.CreatureCast or Trigger.CreatureOrSpacecraftCast or Trigger.InstantOrSorceryCast or Trigger.NoncreatureCast)
                or (Trigger.NoncreatureCast, Trigger.CreatureOrSpacecraftCast or Trigger.InstantOrSorceryCast)
                or (Trigger.CreatureOrSpacecraftCast, Trigger.CreatureCast)
            || (source != subject && (effect.Trigger, trigger) is
                (Trigger.OtherCreatureDies, Trigger.CreatureDies) or (Trigger.OtherCreatureEnters, Trigger.CreatureEnters));
        return matches && (!watchesEveryPlayerOnly || effect.WatchesEveryPlayer)
            && (effect.TokenType is null || effect.TokenType == tokenType) && source.IsActive(effect)
            && (effect.EndStepRule == EndStepRule.None || MeetsEndStepCondition(effect.EndStepRule));
    }

    /// <summary>Drains the trigger queue when the driver has enabled queued resolution.</summary>
    internal void ResolveTriggers() => _triggers?.Resolve();

    /// <summary>Forecasts the direct loss a discard or opposing cast event can deal to the acting player.</summary>
    internal int QueuedLifeLoss(Trigger trigger, bool own, int additionalCasts = 0)
    {
        if (_triggers is null || Driver.Finished)
        {
            return 0;
        }

        int loss = 0;
        foreach (Permanent source in _investigationSnapshot?.Listeners ?? Board)
        {
            if (source.Removed || !CanQueueFrom(source, trigger))
            {
                continue;
            }

            foreach (Effect effect in source.Card.Effects)
            {
                bool drainsPlayer = own ? effect.Kind == EffectKind.LifeLoss
                    : effect.Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss;
                if (drainsPlayer && MatchesQueuedEffect(source, effect, trigger))
                {
                    loss += MaximumTriggerLifeLoss(source, effect, additionalCasts);
                }
            }
        }

        return loss;
    }

    /// <summary>Forecasts direct losses from the caster's own cast listeners and magecraft.</summary>
    internal int OwnCastLifeLoss(GoldfishCard spell, int additionalCasts)
    {
        if (Driver.Finished)
        {
            return 0;
        }

        bool magecraft = spell.IsInstantOrSorcerySpell && _models.HasMagecraftEvents;
        int veyrans = magecraft ? Board.Count(static source => source.Card.Name == Veyran) : 0;
        int prodigies = magecraft ? Board.Count(static source => source.Card.Name == "Harmonic Prodigy") : 0;
        Trigger queuedTrigger = QueuedCastTrigger(spell);
        int loss = 0;
        foreach (Permanent source in Board)
        {
            if (source.Removed)
            {
                continue;
            }

            foreach (Effect effect in source.Card.Effects)
            {
                if (effect.Kind == EffectKind.LifeLoss && effect.Trigger == Trigger.Magecraft)
                {
                    if (magecraft && source.IsActive(effect))
                    {
                        loss += MagecraftRepetitions(source, veyrans, prodigies)
                            * MaximumTriggerLifeLoss(source, effect, additionalCasts);
                    }
                }
                else if (!source.Land && effect.Kind is (EffectKind.LifeLoss or EffectKind.RalCoinFlip)
                    && MatchesOwnCast(source, effect, spell, queuedTrigger))
                {
                    loss += effect.Kind == EffectKind.RalCoinFlip ? (CanFlipRal ? 1 : 0)
                        : MaximumTriggerLifeLoss(source, effect, additionalCasts);
                }
            }
        }

        return loss;
    }

    /// <summary>Matches the single queued cast event or the separate immediate cast events.</summary>
    private bool MatchesOwnCast(Permanent source, Effect effect, GoldfishCard spell, Trigger queuedTrigger) =>
        _triggers is not null ? MatchesQueuedEffect(source, effect, queuedTrigger)
        : source.IsActive(effect) && (effect.Trigger == Trigger.SpellCast
            || (effect.Trigger == Trigger.InstantOrSorceryCast && spell.IsInstantOrSorcerySpell)
            || (effect.Trigger == Trigger.NoncreatureCast && !spell.IsCreature));

    /// <summary>Computes the highest life loss this effect can resolve for an event with no damage or life amount.</summary>
    private int MaximumTriggerLifeLoss(Permanent source, Effect effect, int additionalCasts)
    {
        if (effect.AmountFromLifeEvent || effect.AmountFromDamage || (effect.RequiresDescendEight && !HasDescendEight))
        {
            return 0;
        }

        return effect.Approximation is { } approximation
            ? approximation.MaximumAmount(ApproximationInput(approximation.Input, source, additionalCasts))
            : effect.AmountFromSourcePower ? Math.Clamp(GoldfishEffects.Power(this, source), 0, CounterLimit)
            : effect.Amount;
    }

    /// <summary>Queues and resolves an event that applies only to the specified source.</summary>
    private void FireSourceEvent(Permanent source, Trigger trigger)
    {
        if (_triggers is null || Driver.Finished
            || !source.Card.Effects.Any(effect => effect.Trigger == trigger) || !_triggers.BeginEvent())
        {
            return;
        }

        QueueListener(source, trigger, source);
        ResolveTriggers();
    }

    /// <summary>Checks whether proliferating would increase any supported counter.</summary>
    internal bool WouldProliferateChangeAnything() => Board.Exists(permanent =>
        permanent.LoyaltyCounters > 0
        || ((permanent.Card.Types & CardType.Spacecraft) != 0 && permanent.Charge > 0)
        || (permanent.Creature && permanent.PowerCounters > 0)
        || (!permanent.Removed && permanent.ForeshadowCounters > 0))
        || Driver.HasPoisonedOpponent;

    /// <summary>Adds to existing supported counter types on the pilot's permanents and to modeled poison.</summary>
    internal void Proliferate()
    {
        var permanents = Board.ToArray();
        int repetitions = 1;
        foreach (var source in permanents)
        {
            if (source.Card.Effects.Any(effect => effect.Kind == EffectKind.DoubleProliferate
                && source.IsActive(effect)))
            {
                repetitions *= 2;
                if (repetitions >= GoldfishTriggerQueue.Limit)
                {
                    repetitions = GoldfishTriggerQueue.Limit;
                    break;
                }
            }
        }

        for (int i = 0; i < repetitions && !Driver.Finished; i++)
        {
            foreach (var permanent in permanents)
            {
                if (!Board.Contains(permanent))
                {
                    continue;
                }

                if (permanent.LoyaltyCounters > 0)
                {
                    AddLoyaltyCounter(permanent);
                }

                if ((permanent.Card.Types & CardType.Spacecraft) != 0 && permanent.Charge > 0)
                {
                    AddCharge(permanent, 1);
                }

                if (permanent.Creature && permanent.PowerCounters > 0 && Board.Contains(permanent))
                {
                    GoldfishEffects.AddPowerCounters(this, permanent, 1);
                }

                if (!permanent.Removed && permanent.ForeshadowCounters > 0)
                {
                    int amount = CounterAmount(permanent.Card, 1);
                    permanent.ForeshadowCounters += amount;
                    RecordCreatureCounterPlacement(permanent, amount);
                }
            }

            Driver.PoisonOpponents(1, alreadyPoisoned: true);
            Driver.ResolvePoisonOutcome();
        }
    }

    /// <summary>Reveals the top card, taking a land into hand or adding a counter to the exploring creature.</summary>
    internal void Explore(Permanent creature)
    {
        int id = TopCard;
        if (id >= 0 && Card(id).IsLand)
        {
            RemoveTop();
            Hand.Add(id);
        }
        else
        {
            RecordSlotAccess(id);
            GoldfishEffects.AddPowerCounters(this, creature, 1);
        }
    }

    /// <summary>Fires the declared attacker's supported effects and commander attack events.</summary>
    internal void FireAttackTriggers(Permanent creature)
    {
        if (_models.HasSpockModels)
        {
            AttackSpock(creature);
        }
        if (_models.HasRalModels)
        {
            AttackRal(creature);
        }
        if (creature.Card.Name == "Ulamog, the Infinite Gyre" && Driver is TableGame.Seat attacker
            && attacker.Game.OpponentWithHighestThreat(attacker) is { } opponent)
        {
            var sacrifices = opponent.Player.Board.OrderBy(p => p.Card.ManaValue).Take(4).ToArray();
            opponent.Player.QueueCreatureDeaths(sacrifices.Where(p => p.Creature).ToArray());
            opponent.Player.PutInGraveyard(sacrifices);
            opponent.Player.ResolveTriggers();
        }
        GoldfishCasal.AttackWithCasal(this, creature);
        GoldfishEffects.Apply(this, creature.Card, Trigger.SelfAttack, creature);
        Policy.Search.Resolve(creature.Card, Trigger.SelfAttack, creature.Charge);
        CommanderEnteredOrAttacked(creature);
    }

    /// <summary>Queues effects listening for a controlled commander's entry or attack.</summary>
    internal void CommanderEnteredOrAttacked(Permanent commander)
    {
        if (_hasCommanderEvents && IsCommander(commander.Id))
        {
            QueueTrigger(Trigger.CommanderEntersOrAttacks, commander, commander.Id);
            ResolveTriggers();
        }
    }

    // Cap each multiplication so repeated doubling cannot overflow.
    internal const int CounterLimit = 1000;

    /// <summary>Computes the number of counters to place after the supported modifiers.</summary>
    internal int CounterAmount(GoldfishCard card, int amount, int tapBonus = 0)
    {
        if (!HasCounterRules || amount <= 0)
        {
            return amount;
        }

        long adjusted = Math.Min(CounterLimit, amount + _tapCounterBonus + tapBonus);
        if (card.IsCreature || card.Station is not null || (card.Types & CardType.Spacecraft) != 0)
        {
            foreach (Permanent source in Board)
            {
                if (source.Card.CounterMultiplier > 1)
                {
                    adjusted = Math.Min(CounterLimit, adjusted * source.Card.CounterMultiplier);
                }
            }
        }

        return Math.Max(amount, (int)adjusted);
    }

    /// <summary>Adds charge counters and checks whether the first-charge event applies.</summary>
    internal void AddCharge(Permanent source, int amount)
    {
        if (amount > 0)
        {
            int counters = CounterAmount(source.Card, amount);
            source.Charge += counters;
            RecordCreatureCounterPlacement(source, counters);
            FireFirstCharge(source);
        }
    }

    /// <summary>Fires the first qualifying charge event for the permanent this turn.</summary>
    private void FireFirstCharge(Permanent source)
    {
        if (_hasFirstChargeEvents && source.LastChargeTurn != _chargeEventTurn)
        {
            source.LastChargeTurn = _chargeEventTurn;
            FireSourceEvent(source, Trigger.FirstCharge);
        }
    }

    internal IReadOnlyList<int> PlayableExile => _playableExile is null ? Array.Empty<int>() : _playableExile;

    /// <summary>Uses an eligible temporary exile permission to play a land.</summary>
    internal bool PlayExiledLand()
    {
        int index = _playableExile?.FindIndex(id => Card(id).IsLand) ?? -1;
        if (index < 0)
        {
            return false;
        }

        var exile = _playableExile!;
        int id = exile[index];
        exile.RemoveAt(index);
        EnterLand(id);
        return true;
    }

    /// <summary>Exiles the top card with permission to play it during the current turn.</summary>
    internal void ExilePlayableTop()
    {
        if (TopCard >= 0)
        {
            _playableExile!.Add(TopCard);
            _health?.SeeCard();
            RemoveTop();
        }
    }

    /// <summary>Exiles the requested cards and puts eligible permanents onto the battlefield.</summary>
    internal void ExilePermanents(int count)
    {
        int[] exiled = new int[Math.Min(count, _remaining)];
        for (int i = 0; i < exiled.Length; i++)
        {
            exiled[i] = TopCard;
            RemoveTop();
        }

        foreach (int id in exiled)
        {
            if (Driver.Finished)
            {
                break;
            }

            GoldfishCard card = Card(id);
            if (card.IsLand)
            {
                EnterLand(id);
            }
            else if (card.IsPermanent)
            {
                Resolve(id);
            }
        }
    }

    /// <summary>Reveals cards for the supported land-search effect and handles the remaining cards.</summary>
    internal void RevealLands(int count, bool tapped)
    {
        var lands = new List<int>(count);
        var rest = new List<int>();
        while (lands.Count < count && TopCard >= 0)
        {
            int id = TopCard;
            RemoveTop();
            (Card(id).IsLand ? lands : rest).Add(id);
        }

        for (int i = rest.Count - 1; i > 0; i--)
        {
            int j = _shuffle.Next(i + 1);
            (rest[i], rest[j]) = (rest[j], rest[i]);
        }

        _library.AsSpan(0, _remaining).CopyTo(_library.AsSpan(rest.Count));
        rest.CopyTo(_library, 0);
        _remaining += rest.Count;

        foreach (int id in lands)
        {
            if (Driver.Finished)
            {
                break;
            }

            EnterLand(id, tapped);
        }
    }

    /// <summary>Checks that the chosen ally is still a creature and a legal modeled target.</summary>
    internal bool CanTargetMarthaAlly(Permanent target) => !target.Removed && target.Creature && Board.Contains(target)
        && !HasMarthaTargetRestrictions();

    /// <summary>Detects board text that prevents a safe choice of an optional ally.</summary>
    private bool HasMarthaTargetRestrictions() =>
        Board.Any(permanent => !permanent.Removed && (permanent.Card.OracleText.Contains("shroud", StringComparison.OrdinalIgnoreCase)
            || permanent.Card.OracleText.Contains("protection from blue", StringComparison.OrdinalIgnoreCase)
            || permanent.Card.OracleText.Contains("protection from everything", StringComparison.OrdinalIgnoreCase)
            || permanent.Card.OracleText.Contains("can't be the target", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Chooses a ready ally for Martha's temporary unblockable effect.</summary>
    private Permanent? PickMarthaCombatTarget(Permanent source)
    {
        return HasMarthaTargetRestrictions() ? null
            : Board.Where(candidate => candidate != source && candidate.Creature && !candidate.Removed
                    && !candidate.Tapped && !candidate.TemporaryUnblockable && Ready(candidate))
                .OrderByDescending(candidate => GoldfishEffects.Power(this, candidate))
                .FirstOrDefault();
    }

    /// <summary>Chooses an eligible creature to receive the supported targeted counter.</summary>
    private Permanent? PickCounterTarget(Permanent source, bool another)
    {
        Permanent? target = null;
        foreach (Permanent candidate in _investigationSnapshot?.CounterTargets ?? Board)
        {
            if ((another && candidate == source) || !candidate.Creature || candidate.Removed
                || !GoldfishCounterEngineCards.CanTargetForCounter(source, candidate))
            {
                continue;
            }

            if (!another && candidate.Card.Effects.Any(effect => effect.Kind == EffectKind.InvestigateFromCounters))
            {
                return candidate;
            }

            if (candidate.Card.Name == "Walking Ballista" && another)
            {
                return candidate;
            }

            if (target is null || candidate.Power > target.Power)
            {
                target = candidate;
            }
        }

        return target;
    }

    /// <summary>Publishes a creature entry and resolves the queued listeners.</summary>
    internal void CreatureEntered(Permanent permanent, bool isToken = false, bool deferTokenBatch = false)
    {
        QueueCreatureEntered(permanent, isToken);
        if (isToken && !deferTokenBatch && HasTokenBatchEvents)
        {
            QueueTrigger(Trigger.TokenBatchEntered);
        }

        ResolveTriggers();
    }

    /// <summary>Publishes the entries of a batch of creature tokens together.</summary>
    internal void CreatureTokenBatchEntered(int first, int count)
    {
        if (count == 0)
        {
            return;
        }

        for (int i = first; i < first + count; i++)
        {
            QueueCreatureEntered(Board[i], isToken: true);
        }

        FinishCreatureTokenBatch(TookFoodReplacementCount);
    }

    /// <summary>Queues the supported listeners for a single creature's entry.</summary>
    private void QueueCreatureEntered(Permanent permanent, bool isToken)
    {
        QueueAltarEntries(permanent);
        QueueTrigger(Trigger.CreatureEnters, permanent);
        if (Driver is TableGame.Seat seat && seat.Game.HasAnyPlayerCreatureEntryEvents && !Driver.Finished)
        {
            QueueRivalTriggers(seat, Trigger.CreatureEnters, permanent);
        }
        if (permanent.Card.Name == DoctorUrza)
        {
            MakeDoctorConstruct(DoctorConstruct);
        }
        if (!isToken && _hasNontokenCreatureEntryEvents)
        {
            QueueTrigger(Trigger.OtherNontokenCreatureEnters, permanent);
        }

        if (isToken && _hasAnyTokenEvents)
        {
            QueueTrigger(Trigger.AnyTokenMade);
        }
    }

    /// <summary>Queues creature death events, removes the creatures, and resolves their triggers.</summary>
    internal void RemoveCreatures(IReadOnlyList<Permanent> dying)
    {
        QueueCreatureDeaths(dying);
        PutInGraveyard(dying);

        ResolveTriggers();
    }

    /// <summary>Queues eligible death listeners against the battlefield state before removal.</summary>
    internal void QueueCreatureDeaths(IReadOnlyList<Permanent> dying)
    {
        if (_triggers?.HasRoom != false && !Driver.Finished)
        {
            // Queue every listener before anything leaves, including the creatures about to die.
            Comparison<Permanent> byCard = (left, right) => Policy.Compare(left.Id, right.Id);
            Permanent[] listeners = Board.ToArray();
            Permanent[] subjects = dying.ToArray();
            Array.Sort(listeners, byCard);
            Array.Sort(subjects, byCard);
            foreach (Permanent subject in subjects)
            {
                if (_triggers?.BeginEvent() == false)
                {
                    break;
                }

                foreach (Permanent source in listeners)
                {
                    QueueListener(source, Trigger.CreatureDies, subject);
                }
            }
        }
    }

    /// <summary>Queues the supported effects of a creature dealing combat damage.</summary>
    internal void QueueCombatDamage(Permanent source, int amount)
    {
        if (_triggers?.BeginEvent() == true)
        {
            QueueListener(source, Trigger.CombatDamage, source, amount);
        }
    }

    /// <summary>Applies the life gain and resolves the resulting listeners.</summary>
    internal void GainLife(int amount)
    {
        if (amount > 0)
        {
            Driver.ChangeLife(amount, checkForLoss: false);
            ResolveTriggers();
        }
    }

    /// <summary>Applies the supported opponent life loss and any resulting gain for the pilot.</summary>
    internal void Drain(Effect effect, int amount, int? casterPosition)
    {
        if (Driver.DrainOpponents(effect.Kind == EffectKind.TargetOpponentLifeLoss, amount, casterPosition) is not int lost)
        {
            return;
        }

        GainLife(effect.GainLifeLost ? lost : effect.DrainLifeGain);
        if (_triggers?.IsResolvingOpponentEvent != true)
        {
            ResolveTriggers();
        }
    }

    /// <summary>Exiles cards until a legal card is found, then offers the supported free cast.</summary>
    internal void Discover(int value)
    {
        int found = -1;
        int index = _remaining - 1;
        for (; index >= 0; index--)
        {
            int id = _library[index];
            RecordSlotAccess(id);
            GoldfishCard card = Card(id);
            if (!card.IsLand && card.ManaValue <= value)
            {
                found = id;
                break;
            }
        }

        int rest = Math.Max(0, index);
        int start = index + 1;
        int skipped = _remaining - start;
        if (skipped > 0)
        {
            int[] bottom = _library.AsSpan(start, skipped).ToArray();
            _shuffle.Shuffle(bottom.AsSpan());
            Array.Copy(_library, 0, _library, skipped, rest);
            bottom.CopyTo(_library, 0);
        }

        _remaining = rest + skipped;
        if (found >= 0)
        {
            Hand.Add(found);
            if (Policy.WantsFreeCast(found, Card(found)))
            {
                Cast(found, free: true);
            }
        }
    }

    /// <summary>Uses remaining land plays while the pilot has legal land candidates.</summary>
    private void PlayAdditionalLands(ref int landPlays)
    {
        int top = TopCard;
        if (landPlays == 0 && !Driver.Finished
            && (PlayExiledLand() || ((CanPlayLandFromTop() || (HistoricTopSource(top) is not null && Card(top).IsLand))
                && Policy.PlayLand())))
        {
            landPlays++;
        }

        if (!_hasAdditionalLands)
        {
            return;
        }

        while (!Driver.Finished)
        {
            int additional = AdditionalLandPlays();
            if (additional == 0 || landPlays >= 1 + additional || !Policy.PlayLand())
            {
                return;
            }

            landPlays++;
        }
    }

    /// <summary>Counts extra land plays granted by active permanents.</summary>
    private int AdditionalLandPlays()
    {
        int plays = 0;
        foreach (Permanent permanent in Board)
        {
            foreach (Effect effect in permanent.Card.Effects)
            {
                if (effect.Kind == EffectKind.AdditionalLand && effect.Trigger == Trigger.Continuous
                    && permanent.IsActive(effect))
                {
                    plays += effect.Amount;
                }
            }
        }

        return plays;
    }
}
