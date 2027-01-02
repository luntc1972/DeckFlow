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
        _milledCards?.Clear();
        ClearTemporaryExile();
        _freeExile?.Clear();
        _cardsDrawn = 0;
        _drawnIntoHand?.Clear();
        _landsEnteredThisTurn = 0;
        PutCounterOnCreature = false;
        PlaneswalkerEntered = false;
        SpellsCastThisTurn = 0;
        NoncreatureSpellsCastThisTurn = 0;
        _instantSorceryCastsThisTurn = 0;
        NonartifactSpellsCastThisTurn = 0;
    }

    /// <summary>Queues eligible battlefield listeners for the given event and context.</summary>
    internal void QueueTrigger(Trigger trigger, Permanent? subject = null, int amount = 0, GoldfishTokenType? tokenType = null,
        int? casterPosition = null, Permanent? skipSource = null, bool rivalEndStep = false,
        int manaSpent = 0, bool instantOrSorcery = false, int? physicalEntries = null)
    {
        if (_triggers is null || Driver.Finished || !_triggers.BeginEvent())
        {
            return;
        }

        foreach (Permanent source in _investigationSnapshot?.Listeners ?? Board)
        {
            if (source != skipSource)
            {
                QueueListener(source, trigger, subject, amount, tokenType, casterPosition, rivalEndStep, manaSpent, instantOrSorcery, physicalEntries);
            }
        }
    }

    internal bool PutCounterOnCreature { get; private set; }
    internal bool PlaneswalkerEntered { get; private set; }

    internal void RecordCounterPlacement(Permanent piece, int amount)
    {
        if (_models.HasTurnEvents && amount != 0 && piece.Creature)
        {
            PutCounterOnCreature = true;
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

    // A forecast must see the same triggers without recording or publishing the event.
    private bool MatchesQueuedEffect(Permanent source, Effect effect, Trigger trigger,
        Permanent? subject, GoldfishTokenType? tokenType = null)
    {
        if ((source.Land && effect.MinimumArtifacts == 0)
            || (effect.CoinFlip is { OwnTurnOnly: true } && !_inOwnTurn)
            || (effect.Kind == EffectKind.RemoveTimeCounter && source.TimeCounters == 0)
            || (effect.Kind == EffectKind.AddExistingCounter && Driver is not TableGame.Seat { Game.StackPilot: { UseCardModels: true } })
            || (trigger == Trigger.EndStep && effect.EndStepDamage?.MeetsCondition(this) == false)
            || (effect.MinimumArtifacts > 0 && ArtifactCount < effect.MinimumArtifacts)
            || !HasDescend(effect.MinimumGraveyardPermanents)
            // Subtype listeners can see nontoken Foods and Clues. Token-only listeners cannot.
            || (trigger is Trigger.TokenSacrificed or Trigger.ClueSacrificed && subject is { Id: >= 0 }
                && effect.Trigger == Trigger.TokenSacrificed && effect.TokenType is null)
            || (effect.Kind == EffectKind.Afterlife && source != subject)
            || (effect.Trigger == Trigger.SelfOrOtherNontokenLegendaryEnters && source != subject
                && subject is not { Id: >= 0, Card.IsLegendary: true })
            || (effect.Trigger == Trigger.OtherNontokenCreatureEnters && source == subject))
        {
            return false;
        }

        bool matches = GoldfishEffects.Matches(effect.Trigger, trigger)
            || (effect.Trigger, trigger) is
                (Trigger.HistoricCastOnceEachTurn, Trigger.HistoricCast)
                or (Trigger.TokenSacrificed, Trigger.ClueSacrificed)
                or (Trigger.CardDrawn, Trigger.SecondCardDrawn)
                or (Trigger.SpellCast, Trigger.CreatureCast or Trigger.CreatureOrSpacecraftCast or Trigger.InstantOrSorceryCast or Trigger.NoncreatureCast)
                or (Trigger.NoncreatureCast, Trigger.CreatureOrSpacecraftCast or Trigger.InstantOrSorceryCast)
                or (Trigger.CreatureOrSpacecraftCast, Trigger.CreatureCast)
            || (source != subject && (effect.Trigger, trigger) is
                (Trigger.OtherCreatureDies, Trigger.CreatureDies) or (Trigger.OtherCreatureEnters, Trigger.CreatureEnters));
        return matches && (effect.TokenType is null || effect.TokenType == tokenType) && source.IsActive(effect);
    }

    /// <summary>Matches a single source's effects to the event and queues their resolution context.</summary>
    private void QueueListener(Permanent source, Trigger trigger, Permanent? subject, int amount = 0,
        GoldfishTokenType? tokenType = null, int? casterPosition = null, bool rivalEndStep = false,
        int manaSpent = 0, bool instantOrSorcery = false, int? physicalEntries = null)
    {
        if (source.Land && trigger != Trigger.TurnStart)
        {
            return;
        }

        for (int index = 0; index < source.Card.Effects.Count; index++)
        {
            Effect effect = source.Card.Effects[index];
            if ((!rivalEndStep || effect.EachEndStep) && manaSpent >= effect.MinimumManaSpent
                && MatchesQueuedEffect(source, effect, trigger, subject, tokenType))
            {
                if (effect.Trigger == Trigger.HistoricCastOnceEachTurn)
                {
                    if (source.LastHistoricCastTurn == Driver.Turn)
                    {
                        continue;
                    }

                    source.LastHistoricCastTurn = Driver.Turn;
                }

                if ((effect.RequiredClassLevel > 0 && (trigger == Trigger.ClassLevel
                        ? source.ClassLevel != effect.RequiredClassLevel : source.ClassLevel < effect.RequiredClassLevel))
                    || (effect.Kind == EffectKind.ExtraDrawCounters && DrawsThisTurn <= effect.Amount)
                    || (effect.Kind == EffectKind.MoveCounters && source.CounterCount == 0))
                {
                    continue;
                }
                Permanent? target = subject;
                if (NeedsCounterRecipient(effect) && Driver is not TableGame.Seat { Game.StackPilot: { UseCardModels: true } })
                {
                    target = CounterRecipient(source, effect);
                    if (target is null)
                    {
                        continue;
                    }
                }
                if (effect.Kind is EffectKind.OtherCreatureCounter or EffectKind.TargetCreatureCounter)
                {
                    target = PickCounterTarget(source, effect);
                    if (target is null)
                    {
                        continue;
                    }
                }

                if (effect.Evasion is { OptionalAlly: true } && Driver is not TableGame.Seat { Game.StackPilot: not null })
                {
                    target = PickEvasionTarget(source);
                }

                if (effect.Kind != EffectKind.Evolve || GoldfishCounterEngineCards.CanEvolve(this, source, subject))
                {
                    int? targetPosition = trigger == Trigger.CombatDamage && effect.Kind != EffectKind.DamageOtherOpponents
                        ? null : casterPosition;
                    if (effect.OptionalTarget != TableRemoval.Victims.None && Driver is not TableGame.Seat { Game.StackPilot: not null })
                    {
                        target = ChoosePermanentTarget(effect);
                        if (target is null)
                        {
                            continue;
                        }
                    }
                    // The stack chooses in APNAP order at placement. Legacy listeners lock
                    // their choices now, before the first trigger in this batch can resolve.
                    if (effect.Kind == EffectKind.DamageAnyTarget && Driver is not TableGame.Seat { Game.StackPilot: not null })
                    {
                        targetPosition = Driver.ChooseDamageTarget();
                        if (!targetPosition.HasValue)
                        {
                            continue;
                        }
                    }
                    int captured = effect.Kind == EffectKind.ChooseLifeModes && Driver is not TableGame.Seat { Game.StackPilot: not null }
                        ? ChooseLifeModes(effect) : amount;
                    // A repeated entry trigger does not create another physical entrant.
                    int extra = physicalEntries == 0 ? 0 : AdditionalTriggers(source, instantOrSorcery
                        || trigger is Trigger.InstantOrSorceryCast or Trigger.CastOrCopyInstantOrSorcery);
                    for (int i = 0; i <= extra; i++)
                    {
                        int eventAmount = i > 0 && trigger == Trigger.OtherPermanentEnters ? physicalEntries ?? amount : captured;
                        _triggers!.Enqueue(this, source, index, target, eventAmount, targetPosition);
                    }
                }
            }
        }
    }

    private int _firstMainLoss;

    // All sources choose before the first resolves. Set aside each mandatory
    // first mode, then charge only the optional modes as they are selected.
    private void QueueFirstMain()
    {
        _firstMainLoss = 0;
        foreach (var source in Board)
        {
            foreach (var effect in source.Card.Effects)
            {
                if (!source.Removed && effect.Kind == EffectKind.ChooseLifeModes && source.IsActive(effect))
                {
                    _firstMainLoss += effect.Rewards![0].LifeLoss;
                }
            }
        }
        QueueTrigger(Trigger.FirstMain);
    }

    // A mode is mandatory. Prefer the first, then add affordable modes in order.
    internal int ChooseLifeModes(Effect effect)
    {
        var modes = effect.Rewards!;
        int selected = 1;
        while (selected < modes.Length)
        {
            var next = modes[selected];
            if (Driver.Life <= effect.ModeLifeReserve + _firstMainLoss + next.LifeLoss
                || (next.Kind == GoldfishRewardKind.Draw && !CanDrawOptionally(next.Count)))
            {
                break;
            }
            _firstMainLoss += next.LifeLoss;
            selected++;
        }
        return selected;
    }

    internal void ResolveLifeModes(Effect effect, int selected)
    {
        using var deferred = _triggers!.DeferUntilRuleCompletes();
        foreach (var reward in effect.Rewards!.Take(selected))
        {
            GoldfishEffects.ResolveReward(this, reward);
            Driver.ChangeLife(-reward.LifeLoss, checkForLoss: true);
        }
    }

    internal GoldfishTriggerQueue? SoloTriggers => _triggers?.Solo is null ? null : _triggers;

    /// <summary>Drains the trigger queue when the driver has enabled queued resolution.</summary>
    internal void ResolveTriggers() => _triggers?.Resolve();

    /// <summary>Queues and resolves an event that applies only to the specified source.</summary>
    private void FireSourceEvent(Permanent source, Trigger trigger, int repetitions = 1)
    {
        if (_triggers is null || Driver.Finished || !source.Card.Effects.Any(effect => effect.Trigger == trigger))
        {
            return;
        }

        for (int i = 0; i < repetitions && _triggers.BeginEvent(); i++)
        {
            QueueListener(source, trigger, source);
        }
        ResolveTriggers();
    }

    /// <summary>Checks whether a paid proliferation can increase any supported counter.</summary>
    internal bool WouldProliferateChangeAnything() => Board.Exists(permanent => !permanent.Removed
        && (permanent.TimeCounters > 0 || permanent.LoreCounters > 0 || permanent.LoyaltyCounters > 0 || permanent.ForeshadowCounters > 0
            || (permanent.Charge > 0 && ((permanent.Card.Types & CardType.Spacecraft) != 0 || permanent.StoresCounters))
            || ((permanent.Creature || permanent.StoresCounters) && permanent.PowerCounters > 0)))
        || Driver.HasPoisonedOpponent;

    /// <summary>Adds to existing supported counter types on the pilot's permanents and to modeled poison.</summary>
    internal void Proliferate()
    {
        // A copied proliferation can cross several chapter boundaries during a single effect.
        using var chapterScope = HasLandSagas ? _triggers!.DeferUntilRuleCompletes() : default;
        var permanents = Board.ToArray();
        int repetitions = 1;
        foreach (var source in permanents)
        {
            foreach (var effect in source.Card.Effects)
            {
                if (effect.Kind == EffectKind.DoubleProliferate && source.IsActive(effect))
                {
                    repetitions = (int)Math.Min(GoldfishTriggerQueue.Limit, (long)repetitions * effect.Amount);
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

                if (permanent.LoreCounters > 0)
                {
                    PlaceLore(permanent, 1);
                }

                if (permanent.LoyaltyCounters > 0)
                {
                    permanent.LoyaltyCounters++;
                    RecordCounterPlacement(permanent, 1);
                }

                if (permanent.Charge > 0 && ((permanent.Card.Types & CardType.Spacecraft) != 0 || permanent.StoresCounters))
                {
                    AddCharge(permanent, 1);
                }

                if ((permanent.Creature || permanent.StoresCounters) && permanent.PowerCounters > 0 && Board.Contains(permanent))
                {
                    GoldfishEffects.AddPowerCounters(this, permanent, 1);
                }

                if (!permanent.Removed && permanent.TimeCounters > 0)
                {
                    permanent.TimeCounters += CounterAmount(permanent.Card, 1);
                    RecordCounterPlacement(permanent, 1);
                }
                if (!permanent.Removed && permanent.ForeshadowCounters > 0)
                {
                    permanent.ForeshadowCounters += CounterAmount(permanent.Card, 1);
                    RecordCounterPlacement(permanent, 1);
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
            PutIntoHand(id);
        }
        else
        {
            RecordSlotAccess(id);
            // The permanent still explores after it leaves, but only a surviving object gets a counter.
            if (!creature.Removed)
            {
                GoldfishEffects.AddPowerCounters(this, creature, 1);
            }
        }
    }

    /// <summary>Fires the declared attacker's supported effects and commander attack events.</summary>
    internal void FireAttackTriggers(Permanent creature, int? defendingSeat = null)
    {
        var solo = SoloTriggers;
        using var deferred = solo?.DeferUntilRuleCompletes();
        if (creature.Card.AttackTransform is not null)
        {
            TriggerTransformation(creature, GoldfishStackPilot.ModelAbility.AttackTransform);
        }
        GoldfishEffects.Apply(this, creature.Card, Trigger.SelfAttack, creature, defendingSeat: defendingSeat);
        var queue = Driver is TableGame.Seat { Game.StackPilot.UseCardModels: true } ? _triggers : solo;
        if (queue is null)
        {
            Policy.Search.Resolve(creature.Card, Trigger.SelfAttack, creature.Charge);
        }
        else if (creature.Card.Search is { } tutor && GoldfishEffects.Matches(tutor.Trigger, Trigger.SelfAttack)
            && tutor.MinimumCharge <= creature.Charge)
        {
            queue.EnqueueEntrySearch(this, creature, new GoldfishSearch.EntryTrigger(creature.Card, creature.Charge, false, Trigger.SelfAttack));
        }
        CommanderEnteredOrAttacked(creature);
    }

    internal void ResolveAnnihilator(int count, int? defendingSeat)
    {
        if (Driver is not TableGame.Seat attacker || defendingSeat is not int position || position == attacker.Position
            || attacker.Game.Seats[position] is not { Loss: null } defender)
        {
            return;
        }

        defender.Player.SacrificeCheapestPermanents(count);
    }

    /// <summary>Queues effects listening for a controlled commander's entry or attack.</summary>
    internal void CommanderEnteredOrAttacked(Permanent commander, int repetitions = 1)
    {
        if (_hasCommanderEvents && IsCommander(commander.Id))
        {
            for (int i = 0; i < repetitions; i++)
            {
                QueueTrigger(Trigger.CommanderEntersOrAttacks, commander, commander.Id);
            }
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
            source.Charge += CounterAmount(source.Card, amount);
            RecordCounterPlacement(source, amount);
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
        _extendedExile?.Remove(id);
        _freeExile?.Remove(id);
        EnterLand(id);
        return true;
    }

    private Dictionary<int, int>? _extendedExile;

    private void ClearTemporaryExile(bool endOfOwnTurn = false)
    {
        if (_extendedExile is null || _extendedExile.Count == 0)
        {
            _playableExile?.Clear();
            return;
        }

        for (int i = _playableExile!.Count - 1; i >= 0; i--)
        {
            int id = _playableExile[i];
            if (!_extendedExile.TryGetValue(id, out int expiry) || (endOfOwnTurn && Driver.OwnTurns >= expiry))
            {
                _extendedExile.Remove(id);
                _playableExile.RemoveAt(i);
            }
        }
    }

    /// <summary>Exiles the top card with permission to play it for the specified duration.</summary>
    internal void ExilePlayableTop(bool playFree = false, bool throughNextOwnTurn = false)
    {
        if (TopCard >= 0)
        {
            _playableExile!.Add(TopCard);
            if (throughNextOwnTurn)
            {
                (_extendedExile ??= new())[TopCard] = Driver.OwnTurns + 1;
            }
            if (playFree)
            {
                (_freeExile ??= new()).Add(TopCard);
            }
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
    internal bool CanTargetForEvasion(Permanent source, Permanent target) =>
        source != target && !target.Removed && target.Creature && Board.Contains(target)
        && GoldfishCounterEngineCards.CanTargetControlledCreature(this, source, target);

    /// <summary>Prefers a ready attacker for temporary evasion.</summary>
    internal Permanent? PickEvasionTarget(Permanent source) =>
        Board.Where(candidate => !candidate.Tapped && !candidate.TemporaryUnblockable && Ready(candidate)
                && CanTargetForEvasion(source, candidate))
            .MaxBy(candidate => GoldfishEffects.Power(this, candidate));

    // A finite combo's draw budget assumes these counters go to the selected payoff.
    internal Permanent? PreferredCounterTarget { get; set; }

    /// <summary>Chooses an eligible creature to receive the supported targeted counter.</summary>
    private Permanent? PickCounterTarget(Permanent source, Effect effect)
    {
        bool another = effect.Kind == EffectKind.OtherCreatureCounter;
        bool tokenTrigger = Driver is TableGame.Seat && IsTokenCounter(effect);
        Permanent? target = null;
        Permanent? recurring = null;
        foreach (Permanent candidate in _investigationSnapshot?.CounterTargets ?? Board)
        {
            if ((another && candidate == source) || !candidate.Creature || candidate.Removed
                || !GoldfishCounterEngineCards.CanTargetForCounter(source, candidate))
            {
                continue;
            }

            // Separate the repeatable target from the creature that ends the sequence.
            if (tokenTrigger && InvestigatesFromCounters(candidate))
            {
                recurring ??= candidate;
                continue;
            }
            if (!another && InvestigatesFromCounters(candidate))
            {
                return candidate;
            }

            if (TableGame.IsCounterDamageSource(candidate.Card) && another)
            {
                if (!tokenTrigger)
                {
                    return candidate;
                }

                if (target is null || target != PreferredCounterTarget)
                {
                    target = candidate;
                }
            }
            else if (target is null || (candidate.Power > target.Power && (!tokenTrigger || !TableGame.IsCounterDamageSource(target.Card))))
            {
                target = candidate;
            }
        }

        if (recurring is not null && (target is null || ShouldRepeatInvestigation(recurring)))
        {
            return recurring;
        }

        return target;
    }

    // Mandatory cast triggers resolve before the spell, even if it would otherwise win.
    internal bool WouldOverdrawOnLegendaryCast(GoldfishCard spell)
    {
        if (!_hasLegendaryCastEvents || !spell.IsLegendary || spell.IsLand)
        {
            return false;
        }

        int left = Library.Length;
        foreach (var permanent in Board)
        {
            if (permanent.Removed)
            {
                continue;
            }
            foreach (var effect in permanent.Card.Effects)
            {
                if (effect is { Trigger: Trigger.LegendarySpellCast, Kind: EffectKind.Draw, OptionalDraw: false }
                    && permanent.IsActive(effect) && LifeGainedThisTurn >= effect.MinimumLifeGained)
                {
                    left -= effect.Amount;
                    if (left < 0)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    internal static bool IsTokenCounter(Effect effect) =>
        effect is { Kind: EffectKind.OtherCreatureCounter, Trigger: Trigger.AnyTokenMade, Amount: > 0, TokenType: null };

    internal static bool IsCounterInvestigation(Effect effect) =>
        effect is { Kind: EffectKind.InvestigateFromCounters, Trigger: Trigger.SelfCountersAdded };

    internal static bool InvestigatesFromCounters(Permanent creature) =>
        creature.Card.Effects.Any(effect => IsCounterInvestigation(effect) && creature.IsActive(effect));

    // Forecast only the one-investigator, one-counter-per-Clue case. The activation
    // itself must still resolve through the stack and may be answered.
    internal Permanent? OutletAfterInvestigations(Permanent investigator, out int clues)
    {
        clues = CounterAmount(investigator.Card, investigator.PowerCounters);
        if (_triggers is null || clues > _triggers.RemainingTriggers - 1
            || CounterAmount(investigator.Card, 1) != 1 || ReplacesInvestigation() || HasExtraTokenTriggers())
        {
            return null;
        }

        Permanent? target = null;
        int investigations = 0;
        foreach (var piece in Board)
        {
            if (piece.Removed)
            {
                continue;
            }
            foreach (var effect in piece.Card.Effects)
            {
                if (!piece.IsActive(effect))
                {
                    continue;
                }
                if (effect.Trigger == Trigger.SelfCountersAdded && piece.Creature)
                {
                    if (piece != investigator || !IsCounterInvestigation(effect) || ++investigations > 1)
                    {
                        return null;
                    }
                }
                if (IsTokenCounter(effect))
                {
                    if (target is not null || effect.Amount != 1)
                    {
                        return null;
                    }
                    target = PickCounterTarget(piece, effect);
                    if (target is null || !TableGame.IsCounterDamageSource(target.Card))
                    {
                        return null;
                    }
                }
            }
        }
        return target;
    }

    private bool HasExtraTokenTriggers() =>
        Board.Exists(piece => !piece.Removed && piece.Card.Effects.Any(effect =>
            piece.IsActive(effect) && (effect.Trigger is Trigger.OtherPermanentEnters or Trigger.TokenBatchEntered or Trigger.TokenMade
                || (effect.Trigger == Trigger.AnyTokenMade && !IsTokenCounter(effect)))));

    private bool ShouldRepeatInvestigation(Permanent investigator)
    {
        // Resolve each iteration for priority and token listeners. Prefer an immediate exit
        // when the next counter can fan out into several investigations or token events.
        return _triggers is not null && _models.CardRules.ComboPolicy.RepeatInvestigation(
            investigator.PowerCounters, HasExtraTokenTriggers(), _triggers.RemainingTriggers, _script?.InvestigationCounterGoal)
            && CounterAmount(investigator.Card, 1) == 1 && !ReplacesInvestigation();
    }

    internal void CheckMandatoryInvestigation(Permanent investigator)
    {
        if (Driver is not TableGame.Seat seat || Driver.Finished || investigator.Removed
            || !investigator.Creature || !Board.Contains(investigator) || !InvestigatesFromCounters(investigator))
        {
            return;
        }

        // Another mandatory token payoff may end the game before the next repetition.
        // Milling alone does not cause a loss until the next attempted draw.
        if (Board.Exists(piece => !piece.Removed && piece.Card.Effects.Any(effect =>
            piece.IsActive(effect) && (effect.Trigger is Trigger.TokenMade or Trigger.AnyTokenMade
                or Trigger.TokenBatchEntered or Trigger.OtherPermanentEnters)
            && !IsTokenCounter(effect) && effect.Kind != EffectKind.MillOpponents
            && (effect.Kind != EffectKind.LifeGain || Board.Exists(listener => !listener.Removed
                && listener.Card.Effects.Any(payoff => payoff.Trigger == Trigger.LifeGained && listener.IsActive(payoff)))))))
        {
            return;
        }

        foreach (var source in Board)
        {
            if (source == investigator || source.Removed
                || !source.Card.Effects.Any(effect => IsTokenCounter(effect) && source.IsActive(effect))
                || !GoldfishCounterEngineCards.CanTargetForCounter(source, investigator))
            {
                continue;
            }

            if (!Board.Exists(other => other != source && other.Creature && !other.Removed
                && GoldfishCounterEngineCards.CanTargetForCounter(source, other) && !InvestigatesFromCounters(other)))
            {
                seat.Game.DrawForMandatoryLoop();
                return;
            }
        }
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
    internal void CreatureTokenBatchEntered(int first, int count, ResourceBatch additions)
    {
        if (count == 0)
        {
            return;
        }

        for (int i = first; i < first + count; i++)
        {
            QueueCreatureEntered(Board[i], isToken: true);
        }

        FinishCreatureTokenBatch(additions);
    }

    /// <summary>Queues the supported listeners for a single creature's entry.</summary>
    private void QueueCreatureEntered(Permanent permanent, bool isToken)
    {
        if (isToken)
        {
            ApplyEntryReplacements(permanent);
        }

        int triggers = EntryTriggerCount(permanent);
        // Ordinary entries previously settled their gains before native entry triggers.
        // Token listeners stay queued until the enclosing batch is ready to resolve.
        if (QueueCreatureEntryRules(permanent) && !isToken)
        {
            ResolveTriggers();
        }
        for (int i = 0; i < triggers; i++)
        {
            QueueNativeCreatureEntered(permanent, isToken, i == 0 ? 1 : 0);
        }
        if (permanent.Card.Rules.Count > 0)
        {
            TriggerEntryRules(permanent, triggers);
        }
    }

    private void QueueNativeCreatureEntered(Permanent permanent, bool isToken, int physicalEntries)
    {
        QueuePermanentEntries(permanent, physicalEntries: physicalEntries);
        QueueTrigger(Trigger.CreatureEnters, permanent, physicalEntries: physicalEntries);
        if (!isToken && _hasNontokenCreatureEntryEvents)
        {
            QueueTrigger(Trigger.OtherNontokenCreatureEnters, permanent, physicalEntries: physicalEntries);
        }

        if (isToken && _hasAnyTokenEvents)
        {
            QueueTrigger(Trigger.AnyTokenMade, physicalEntries: physicalEntries);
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
        if (_triggers?.CanSubmitEvent != false && !Driver.Finished)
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
    internal void QueueCombatDamage(Permanent source, int amount, int? defender = null)
    {
        if (_triggers?.BeginEvent() == true)
        {
            QueueListener(source, Trigger.CombatDamage, source, amount, casterPosition: defender);
        }
        QueueArtifactCombatGrants(source, amount);
    }

    /// <summary>Collects the defender's listeners once per connecting creature, before combat deaths.</summary>
    internal void QueueCombatDamageTaken()
    {
        if (!_models.HasCombatDamageTakenRules || _triggers is null)
        {
            return;
        }

        foreach (var source in Board)
        {
            if (source.Removed || source.Land)
            {
                continue;
            }

            var rules = source.Card.Rules;
            for (int index = 0; index < rules.Count; index++)
            {
                var rule = rules[index];
                if (rule.When == GoldfishRuleEvent.CreatureDealsCombatDamageToYou && source.Charge >= rule.MinimumCharge)
                {
                    int extra = AdditionalTriggers(source);
                    for (int i = 0; i <= extra; i++)
                    {
                        _triggers.EnqueueRule(this, source, index);
                    }
                }
            }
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
        ResolveTriggers();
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
            // Discover casts from exile. Only move the hit to hand if no cast was committed.
            int taken = CardsTakenFromOrigin;
            if (Policy.WantsFreeCast(found, Card(found), out int? selectedX))
            {
                Cast(found, free: true, selectedX: selectedX);
            }
            if (CardsTakenFromOrigin == taken)
            {
                PutIntoHand(found);
            }
        }
    }

    /// <summary>Uses remaining land plays while the pilot has legal land candidates.</summary>
    private void PlayAdditionalLands(ref int landPlays)
    {
        int top = TopCard;
        if (landPlays == 0 && !Driver.Finished
            && (Policy.PlayLand(temporaryOnly: true) || ((CanPlayLandFromTop() || (HistoricTopSource(top) is not null && Card(top).IsLand))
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
