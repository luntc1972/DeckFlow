using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private const int TriggerEventLimit = 1_000;

    private readonly Queue<(Permanent Source, int EffectIndex, int Amount, int Parent)>? _pendingTriggers;
    private readonly List<(Permanent Source, int EffectIndex, int Parent)>? _triggerPaths;
    private int _triggerPath = -1;
    private int _triggerEvents;
    private int _chargeEventTurn;
    private readonly bool _hasAdditionalLands;
    private int _cardsDrawn;

    internal bool BatchDeaths { get; }
    internal bool HasActivations { get; }

    internal void BeginTriggerTurn()
    {
        _triggerEvents = 0;
        if (_playableExile is not null)
        {
            _chargeEventTurn++;
            _playableExile.Clear();
        }
        _cardsDrawn = 0;
    }

    private void QueueTrigger(Trigger trigger, Permanent? subject = null, int amount = 0)
    {
        if (_pendingTriggers is null || Game.Finished)
        {
            return;
        }

        if (_triggerEvents >= TriggerEventLimit)
        {
            return;
        }

        _triggerEvents++;
        foreach (Permanent source in Board)
        {
            QueueListener(source, trigger, subject, amount);
        }
    }

    private void QueueListener(Permanent source, Trigger trigger, Permanent? subject, int amount = 0)
    {
        if (source.Land)
        {
            return;
        }

        for (int index = 0; index < source.Card.Effects.Count; index++)
        {
            Effect effect = source.Card.Effects[index];
            if (effect.Kind == EffectKind.Afterlife && source != subject)
            {
                continue;
            }

            bool matches = GoldfishEffects.Matches(effect.Trigger, trigger)
                || (effect.Trigger, trigger) is
                    (Trigger.CardDrawn, Trigger.SecondCardDrawn)
                    or (Trigger.SpellCast, Trigger.CreatureCast or Trigger.CreatureOrSpacecraftCast or Trigger.InstantOrSorceryCast or Trigger.NoncreatureCast)
                    or (Trigger.NoncreatureCast, Trigger.CreatureOrSpacecraftCast or Trigger.InstantOrSorceryCast)
                    or (Trigger.CreatureOrSpacecraftCast, Trigger.CreatureCast)
                || (source != subject && (effect.Trigger, trigger) is
                    (Trigger.OtherCreatureDies, Trigger.CreatureDies) or (Trigger.OtherCreatureEnters, Trigger.CreatureEnters));
            if (matches && source.Charge >= effect.MinimumCharge && !OnTriggerPath(source, index))
            {
                _pendingTriggers!.Enqueue((source, index, amount, _triggerPath));
            }
        }
    }

    private bool OnTriggerPath(Permanent source, int index)
    {
        for (int path = _triggerPath; path >= 0;)
        {
            var ability = _triggerPaths![path];
            if (source == ability.Source && index == ability.EffectIndex)
            {
                return true;
            }

            path = ability.Parent;
        }

        return false;
    }

    private void ResolveTriggers()
    {
        if (_pendingTriggers is null || _triggerPaths is null || _triggerPath >= 0)
        {
            return;
        }

        while (!Game.Finished && _pendingTriggers.TryDequeue(out var pending))
        {
            _triggerPath = _triggerPaths.Count;
            _triggerPaths.Add((pending.Source, pending.EffectIndex, pending.Parent));
            GoldfishEffects.ApplyEffect(this, pending.Source.Card.Effects[pending.EffectIndex], pending.Source, pending.Amount);
        }

        _triggerPath = -1;
        _triggerPaths.Clear();
        _pendingTriggers.Clear();
    }

    private void FireSourceEvent(Permanent source, Trigger trigger)
    {
        if (_pendingTriggers is null || _triggerEvents >= TriggerEventLimit || Game.Finished
            || !source.Card.Effects.Any(effect => effect.Trigger == trigger))
        {
            return;
        }

        _triggerEvents++;
        QueueListener(source, trigger, source);
        ResolveTriggers();
    }

    internal void UseClues()
    {
        for (int used = 0; used < 5 && Clues > 0 && !Game.Finished && _triggerEvents < TriggerEventLimit; used++)
        {
            if (TopCard < 0 || !Mana.Pay(ClueCost))
            {
                break;
            }

            Clues--;
            Fire(Trigger.ClueSacrificed);
            if (!Game.Finished)
            {
                Draw(1);
            }
        }
    }

    private static readonly Cost ClueCost = new() { Generic = 2 };

    internal void Proliferate()
    {
        var permanents = Board.ToArray();
        int repetitions = 1;
        foreach (var source in permanents)
        {
            if (source.Card.Effects.Any(effect => effect.Kind == EffectKind.DoubleProliferate
                && source.Charge >= effect.MinimumCharge))
            {
                repetitions *= 2;
                if (repetitions >= TriggerEventLimit)
                {
                    repetitions = TriggerEventLimit;
                    break;
                }
            }
        }

        for (int i = 0; i < repetitions && !Game.Finished; i++)
        {
            foreach (var permanent in permanents)
            {
                if (!Board.Contains(permanent))
                {
                    continue;
                }

                if ((permanent.Card.Types & CardType.Spacecraft) != 0 && permanent.Charge > 0)
                {
                    AddCharge(permanent, 1);
                }

                if (permanent.Creature && permanent.PowerCounters > 0 && Board.Contains(permanent))
                {
                    GoldfishEffects.AddPowerCounters(permanent, 1);
                }
            }

            foreach (var rival in Game.Rivals)
            {
                if (rival.Alive && rival.Poison > 0)
                {
                    rival.Poison++;
                }
            }
            Game.CheckOpponents(GoldfishStatistics.Outcome.Combat);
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
            GoldfishEffects.AddPowerCounters(creature, 1);
        }
    }

    internal void CommanderEnteredOrAttacked(Permanent commander)
    {
        if (_hasCommanderEvents && commander.Id >= 0 && commander.Id < CommanderCount)
        {
            QueueTrigger(Trigger.CommanderEntersOrAttacks, commander, commander.Id);
            ResolveTriggers();
        }
    }

    internal void AddCharge(Permanent source, int amount)
    {
        if (amount > 0)
        {
            source.Charge += amount;
            FireFirstCharge(source);
        }
    }

    private void FireFirstCharge(Permanent source)
    {
        if (_playableExile is not null && source.LastChargeTurn != _chargeEventTurn)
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
        EnterLand(id, !Card(id).EntersUntapped);
        return true;
    }

    internal void ExilePlayableTop()
    {
        if (TopCard >= 0)
        {
            _playableExile!.Add(TopCard);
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
            if (Game.Finished)
            {
                break;
            }

            GoldfishCard card = Card(id);
            if (card.IsLand)
            {
                EnterLand(id, !card.EntersUntapped);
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
            if (Game.Finished)
            {
                break;
            }

            EnterLand(id, tapped || !Card(id).EntersUntapped);
        }
    }

    internal void CreatureEntered(Permanent permanent)
    {
        QueueTrigger(Trigger.CreatureEnters, permanent);
        ResolveTriggers();
    }

    internal void RemoveCreatures(IReadOnlyList<Permanent> dying)
    {
        if (_triggerEvents < TriggerEventLimit && !Game.Finished)
        {
            // Queue every listener before anything leaves, including the creatures about to die.
            Comparison<Permanent> byCard = (left, right) => Policy.Compare(left.Id, right.Id);
            Permanent[] listeners = Board.ToArray();
            Permanent[] subjects = dying.ToArray();
            Array.Sort(listeners, byCard);
            Array.Sort(subjects, byCard);
            foreach (Permanent subject in subjects)
            {
                if (_triggerEvents == TriggerEventLimit)
                {
                    break;
                }

                _triggerEvents++;
                foreach (Permanent source in listeners)
                {
                    QueueListener(source, Trigger.CreatureDies, subject);
                }
            }
        }

        foreach (Permanent subject in dying)
        {
            RemoveFromBoard(subject);
        }

        ResolveTriggers();
    }

    internal void GainLife(int amount)
    {
        if (amount > 0)
        {
            Game.Life += amount;
            QueueTrigger(Trigger.LifeGained, amount: amount);
            ResolveTriggers();
        }
    }

    internal void Drain(Effect effect, int amount)
    {
        GoldfishRival? target = null;
        if (effect.Kind == EffectKind.TargetOpponentLifeLoss)
        {
            foreach (GoldfishRival rival in Game.Rivals)
            {
                if (rival.Alive && (target is null || rival.Life < target.Life))
                {
                    target = rival;
                }
            }

            if (target is null)
            {
                return;
            }
        }

        int lost = 0;
        foreach (GoldfishRival rival in Game.Rivals)
        {
            if (rival.Alive && (target is null || target == rival))
            {
                rival.Life -= amount;
                lost += amount;
                if (amount > 0)
                {
                    QueueTrigger(Trigger.OpponentLifeLost, amount: amount);
                }
            }
        }

        Game.CheckOpponents(Outcome.Drain);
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
        if (landPlays == 0 && !Game.Finished
            && (PlayExiledLand() || (CanPlayLandFromTop() && Policy.PlayLand())))
        {
            landPlays++;
        }

        if (!_hasAdditionalLands)
        {
            return;
        }

        while (!Game.Finished)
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
                    && permanent.Charge >= effect.MinimumCharge)
                {
                    plays += effect.Amount;
                }
            }
        }

        return plays;
    }
}
