using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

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

    internal void BeginTriggerTurn()
    {
        _triggers?.BeginTurn();
        BeginTurnState();
    }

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

    internal void QueueTrigger(Trigger trigger, Permanent? subject = null, int amount = 0, GoldfishTokenType? tokenType = null,
        int? casterPosition = null, Permanent? skipSource = null)
    {
        if (_triggers is null || Driver.Finished || !_triggers.BeginEvent())
        {
            return;
        }

        foreach (Permanent source in _investigationSnapshot?.Listeners ?? Board)
        {
            if (source != skipSource)
            {
                QueueListener(source, trigger, subject, amount, tokenType, casterPosition);
            }
        }
    }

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

    private void QueueListener(Permanent source, Trigger trigger, Permanent? subject, int amount = 0,
        GoldfishTokenType? tokenType = null, int? casterPosition = null)
    {
        if (source.Land)
        {
            return;
        }

        for (int index = 0; index < source.Card.Effects.Count; index++)
        {
            Effect effect = source.Card.Effects[index];
            if ((effect.Kind == EffectKind.Afterlife && source != subject)
                || (effect.Trigger == Trigger.OtherNontokenCreatureEnters && source == subject))
            {
                continue;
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
            if (matches && (effect.TokenType is null || effect.TokenType == tokenType) && source.IsActive(effect))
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

    internal void ResolveTriggers() => _triggers?.Resolve();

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
                    permanent.LoyaltyCounters++;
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
                    permanent.ForeshadowCounters += CounterAmount(permanent.Card, 1);
                }
            }

            Driver.PoisonOpponents(1, alreadyPoisoned: true);
            Driver.ResolvePoisonOutcome();
        }
    }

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

    internal void FireAttackTriggers(Permanent creature)
    {
        GoldfishCasal.AttackWithCasal(this, creature);
        GoldfishEffects.Apply(this, creature.Card, Trigger.SelfAttack, creature);
        Policy.Search.Resolve(creature.Card, Trigger.SelfAttack, creature.Charge);
        CommanderEnteredOrAttacked(creature);
    }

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

    internal void AddCharge(Permanent source, int amount)
    {
        if (amount > 0)
        {
            source.Charge += CounterAmount(source.Card, amount);
            FireFirstCharge(source);
        }
    }

    private void FireFirstCharge(Permanent source)
    {
        if (_hasFirstChargeEvents && source.LastChargeTurn != _chargeEventTurn)
        {
            source.LastChargeTurn = _chargeEventTurn;
            FireSourceEvent(source, Trigger.FirstCharge);
        }
    }

    internal IReadOnlyList<int> PlayableExile => _playableExile is null ? Array.Empty<int>() : _playableExile;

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

    internal void ExilePlayableTop()
    {
        if (TopCard >= 0)
        {
            _playableExile!.Add(TopCard);
            _health?.SeeCard();
            RemoveTop();
        }
    }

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

    internal bool CanTargetMarthaAlly(Permanent target) => !target.Removed && target.Creature && Board.Contains(target)
        && !HasMarthaTargetRestrictions();

    private bool HasMarthaTargetRestrictions() =>
        Board.Any(permanent => !permanent.Removed && (permanent.Card.OracleText.Contains("shroud", StringComparison.OrdinalIgnoreCase)
            || permanent.Card.OracleText.Contains("protection from blue", StringComparison.OrdinalIgnoreCase)
            || permanent.Card.OracleText.Contains("protection from everything", StringComparison.OrdinalIgnoreCase)
            || permanent.Card.OracleText.Contains("can't be the target", StringComparison.OrdinalIgnoreCase)));

    private Permanent? PickMarthaCombatTarget(Permanent source)
    {
        return HasMarthaTargetRestrictions() ? null
            : Board.Where(candidate => candidate != source && candidate.Creature && !candidate.Removed
                    && !candidate.Tapped && !candidate.TemporaryUnblockable && Ready(candidate))
                .OrderByDescending(candidate => GoldfishEffects.Power(this, candidate))
                .FirstOrDefault();
    }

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

    internal void CreatureEntered(Permanent permanent, bool isToken = false, bool deferTokenBatch = false)
    {
        QueueCreatureEntered(permanent, isToken);
        if (isToken && !deferTokenBatch && HasTokenBatchEvents)
        {
            QueueTrigger(Trigger.TokenBatchEntered);
        }

        ResolveTriggers();
    }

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

    private void QueueCreatureEntered(Permanent permanent, bool isToken)
    {
        QueueAltarEntries(permanent);
        QueueTrigger(Trigger.CreatureEnters, permanent);
        if (!isToken && _hasNontokenCreatureEntryEvents)
        {
            QueueTrigger(Trigger.OtherNontokenCreatureEnters, permanent);
        }

        if (isToken && _hasAnyTokenEvents)
        {
            QueueTrigger(Trigger.AnyTokenMade);
        }
    }

    internal void RemoveCreatures(IReadOnlyList<Permanent> dying)
    {
        QueueCreatureDeaths(dying);
        foreach (Permanent subject in dying)
        {
            RemoveFromBoard(subject);
        }

        ResolveTriggers();
    }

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

    internal void QueueCombatDamage(Permanent source, int amount)
    {
        if (_triggers?.BeginEvent() == true)
        {
            QueueListener(source, Trigger.CombatDamage, source, amount);
        }
    }

    internal void GainLife(int amount)
    {
        if (amount > 0)
        {
            Driver.ChangeLife(amount, checkForLoss: false);
            ResolveTriggers();
        }
    }

    internal void Drain(Effect effect, int amount, int? casterPosition)
    {
        if (Driver.DrainOpponents(effect.Kind == EffectKind.TargetOpponentLifeLoss, amount, casterPosition) is not int lost)
        {
            return;
        }

        GainLife(effect.GainLifeLost ? lost : effect.DrainLifeGain);
        ResolveTriggers();
    }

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
