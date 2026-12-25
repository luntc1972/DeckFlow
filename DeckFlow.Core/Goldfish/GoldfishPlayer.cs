using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed class Permanent(GoldfishCard card, int id, int turn, bool land, bool tapped, int power)
    {
        internal GoldfishCard Card { get; } = card;
        internal int Id { get; } = id;
        internal int Entered { get; } = turn;
        internal bool Land { get; } = land;
        internal bool Tapped { get; set; } = tapped;
        internal int Charge { get; set; }
        internal bool IsActive(Effect effect) => Charge >= effect.MinimumCharge;
        internal bool Removed { get; set; }
        internal bool Creature => !Land && (LeavesAfterCombat || Card.IsCreature
            || (Card.Station?.CreatureTier is int tier && Charge >= tier));
        internal int Power { get; set; } = power;
        internal int PowerCounters { get; set; }
        internal int LastChargeTurn { get; set; } = -1;
        internal int TemporaryPower { get; set; }
        internal int? BaseToughness { get; init; } = card.TableToughness;
        internal int StartingPower { get; } = power;
        internal int TemporaryToughness { get; set; }
        internal int ToughnessAdjustment { get; set; }
        internal bool LeavesAtEndOfTurn { get; init; }
        internal bool LeavesAfterCombat { get; init; }
    }

    private readonly GoldfishCard[] _cards;
    private readonly int[] _library;
    private readonly bool _hasLandsFromTop;
    private readonly bool _hasUntappedLands;
    private readonly bool _hasCommanderEvents;
    private readonly bool _hasFirstChargeEvents;
    private readonly List<int>? _playableExile;
    private readonly int[] _casts;
    private readonly Random _shuffle;
    private readonly GoldfishScript? _script;
    private int _remaining;
    private int _lastTurn;

    internal GoldfishPlayer(IGoldfishDriver driver, GoldfishDeck deck, Random shuffle, Random policy, GoldfishScript? script,
        GoldfishTriggerQueue? triggers = null)
    {
        Driver = driver;
        _cards = deck.Commanders.Concat(deck.Library).ToArray();
        _hasCommanderEvents = _cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.CommanderEntersOrAttacks));
        _hasFirstChargeEvents = _cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.FirstCharge));
        if (_cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.PlayExiledTop)))
        {
            _playableExile = new();
        }

        _triggers = triggers;
        if (_triggers is null && _cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is >= Trigger.CreatureDies and <= Trigger.CreatureOrSpacecraftCast or Trigger.OpponentLifeLost
                or Trigger.EntersAndUpkeep or Trigger.CommanderEntersOrAttacks or Trigger.FirstCharge or Trigger.ClueSacrificed
            || (effect.Kind is EffectKind.Discover or EffectKind.RevealLandOrDraw
                && effect.Trigger is not (Trigger.Resolution or Trigger.Activation)))))
        {
            _triggers = new();
        }

        _hasAdditionalLands = _cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.AdditionalLand));
        _hasUntappedLands = _cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.UntappedLands));
        HasLegendaryCreatureMana = _cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.LegendaryCreatureMana));
        HasConvoke = _cards.Any(card => card.HasConvoke);
        HasCycling = _cards.Any(card => card.CyclingCost is not null);
        HasCreatureTapActivations = _cards.Any(card => card.Effects.Any(effect => effect.ActivationSubtype is not null));
        _hasLandsFromTop = _cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.LandsFromTop));
        HasCombatKeywords = _cards.Any(card => card.Effects.Any(effect => effect.Kind is >= EffectKind.DoubleStrike and <= EffectKind.Fabricate));
        HasActivations = _cards.Any(card => card.Effects.Any(effect => effect.ActivationCost is not null));
        BatchDeaths = _cards.Any(card => card.Effects.Any(effect => effect.Trigger is Trigger.CreatureDies or Trigger.OtherCreatureDies));
        _casts = new int[deck.Commanders.Count];
        _library = new int[deck.Library.Count];
        _shuffle = shuffle;
        _script = script;
        PolicyRandom = policy;
        Mana = new GoldfishMana(this);
        Policy = new GoldfishPolicy(this, deck.Combos);
    }

    internal IGoldfishDriver Driver { get; }
    internal Random PolicyRandom { get; }
    internal GoldfishMana Mana { get; }
    internal GoldfishPolicy Policy { get; }
    internal int CardsTakenFromOrigin { get; private set; }

    internal List<int> Hand { get; } = new(12);
    internal List<Permanent> Board { get; } = new(24);
    internal int CommanderCount => _casts.Length;

    internal bool IsCommander(int id) => id >= 0 && id < CommanderCount;
    internal bool[] CommanderInPlay { get; } = new bool[2];
    internal int CreatureCount
    {
        get
        {
            int count = 0;
            foreach (Permanent permanent in Board)
            {
                if (permanent.Creature)
                {
                    count++;
                }
            }

            return count;
        }
    }

    internal bool Ahead
    {
        get
        {
            int power = 0;
            foreach (Permanent permanent in Board)
            {
                if (permanent.Creature)
                {
                    power += permanent.Power;
                }
            }

            return power >= 8;
        }
    }

    internal IReadOnlyList<GoldfishCard> Cards => _cards;

    internal GoldfishCard Card(int id) => _cards[id];
    internal bool IsFirstCommanderCast(int id) => id < CommanderCount && _casts[id] == 0;

    internal int Tax(int id) => id < CommanderCount ? _casts[id] * PodRules.CommanderTax : 0;
    internal bool HasCombatKeywords { get; }
    internal bool HasCreatureTapActivations { get; }
    internal bool HasCycling { get; }
    internal bool HasConvoke { get; }
    internal bool HasLegendaryCreatureMana { get; }
    internal bool AfterCombat { get; private set; }
    internal int Clues { get; set; }

    internal bool Ready(Permanent permanent) => !permanent.Creature
        || permanent.Card.HasHaste || permanent.Entered < _lastTurn;
    internal double CombatRoll() => _script?.CombatRoll?.Invoke() ?? PolicyRandom.NextDouble();

    internal void Open()
    {
        for (int mulligans = 0; ; mulligans++)
        {
            _remaining = _library.Length;
            for (int i = 0; i < _library.Length; i++)
            {
                _library[i] = CommanderCount + _library.Length - i - 1;
            }

            Shuffle();
            Hand.Clear();
            Draw(PodRules.HandSize, opening: true);
            int bottoms = Math.Max(0, mulligans - 1);
            if (_script?.KeepOpeningHand == true || PodRules.HandSize - bottoms == PodRules.MinimumHand
                || Policy.KeepOpeningHand())
            {
                for (int i = 0; i < bottoms; i++)
                {
                    int id = Policy.Discard();
                    Array.Copy(_library, 0, _library, 1, _remaining++);
                    _library[0] = id;
                }

                return;
            }
        }
    }

    internal void TakeTurn()
    {
        BeginTriggerTurn();
        StartOwnTurn();
        if (!Driver.Finished)
        {
            PlayOwnTurn();
            EndTurnState();
            DiscardToHandSize();
        }
    }

    internal void StartOwnTurn()
    {
        AfterCombat = false;
        _lastTurn = Driver.Turn;
        foreach (Permanent permanent in Board)
        {
            permanent.Tapped = false;
        }

        Fire(Trigger.TurnStart);
    }

    internal void PlayOwnTurn()
    {
        Draw(1);
        if (Driver is TableGame.Seat && !Driver.Finished)
        {
            Policy.CheckBoardCombo();
        }

        int landPlays = !Driver.Finished && Policy.PlayLand() ? 1 : 0;
        while (!Driver.Finished)
        {
            PlayAdditionalLands(ref landPlays);
            if (Driver.Finished || !Policy.CastNext())
            {
                break;
            }
        }

        if (!Driver.Finished)
        {
            Policy.Activate();
        }

        if (!Driver.Finished)
        {
            GoldfishStation.Play(this, beforeCombat: true);
            PlayAdditionalLands(ref landPlays);
            if (Driver is TableGame.Seat table)
            {
                table.MainPhase = false;
                GoldfishCombat.Attack(this);
                table.MainPhase = true;
            }
            else
            {
                GoldfishCombat.Attack(this);
            }
        }

        if (!Driver.Finished)
        {
            GoldfishStation.Play(this, beforeCombat: false);
            AfterCombat = true;
            Policy.ActivateCreatureTaps();
            while (!Driver.Finished && ((HasLegendaryCreatureMana && Mana.CanTapLegendaryCreature && Policy.CastNext())
                || (HasConvoke && Policy.CastNext(convokeOnly: true))))
            {
                PlayAdditionalLands(ref landPlays);
            }
            PlayAdditionalLands(ref landPlays);
            while (_playableExile is { Count: > 0 } && !Driver.Finished && Policy.CastNext(exileOnly: true))
            {
                PlayAdditionalLands(ref landPlays);
            }
            UseClues();
            Policy.Cycle(landPlays > 0);
            Fire(Trigger.EndStep);
        }
    }

    internal void EndTurnState()
    {
        _playableExile?.Clear();
        AfterCombat = false;
        for (int i = Board.Count - 1; i >= 0; i--)
        {
            Permanent permanent = Board[i];
            if (permanent.LeavesAtEndOfTurn)
            {
                RemoveFromBoard(permanent);
            }
            else
            {
                permanent.TemporaryPower = 0;
                permanent.TemporaryToughness = 0;
            }
        }
    }

    internal void LeaveTable()
    {
        Board.Clear();
        Hand.Clear();
        _remaining = 0;
    }

    internal void DiscardToHandSize()
    {
        while (Hand.Count > PodRules.HandSize)
        {
            Policy.Discard();
        }
    }

    internal void Draw(int count, bool opening = false, int lifeLoss = 0)
    {
        for (int i = 0; i < count; i++)
        {
            if (_remaining == 0)
            {
                if (!opening)
                {
                    Driver.EmptyLibrary();
                }

                break;
            }

            Hand.Add(_library[--_remaining]);
            if (!opening && _triggers is not null)
            {
                bool second = ++_cardsDrawn == 2;
                QueueTrigger(second ? Trigger.SecondCardDrawn : Trigger.CardDrawn);
            }
        }

        if (lifeLoss > 0)
        {
            Driver.ChangeLife(-(double)lifeLoss, checkForLoss: true);
        }

        ResolveTriggers();
    }

    internal void RevealTop(bool allowFreeCast = true)
    {
        if (_remaining == 0)
        {
            return;
        }

        int id = _library[_remaining - 1];
        GoldfishCard card = Card(id);
        if (card.IsLand)
        {
            _remaining--;
            EnterLand(id, forceTapped: true);
        }
        else
        {
            Draw(1);
            if (allowFreeCast && Policy.WantsFreeCast(id, card) && card.ManaValue <= Policy.DistinctLandNames())
            {
                Cast(id, free: true);
            }
        }
    }

    internal void EnterLand(int id, bool forceTapped = false)
    {
        GoldfishCard card = Card(id);
        bool tapped = forceTapped || !card.EntersUntapped;
        if (tapped && _hasUntappedLands && Board.Exists(source => source.Card.Effects.Any(effect =>
            effect.Kind == EffectKind.UntappedLands && source.IsActive(effect))))
        {
            tapped = false;
        }

        Board.Add(new Permanent(card, id, Driver.Turn, true, tapped, 0));
        Fire(Trigger.Landfall);
    }

    internal bool Cast(int id, bool free = false, TableRemoval.Target target = default, bool paidSweep = false)
    {
        if (Driver.Finished || Driver.Life <= GoldfishPolicy.LifeLoss(Card(id)))
        {
            return false;
        }

        GoldfishCard spell = Card(id);
        if (Driver is TableGame.Seat table && spell.TableInteraction.Kind == TableRemoval.Kind.Sweep
            && !paidSweep && !table.CanSweepWith(spell.TableInteraction))
        {
            return false;
        }

        if (Driver is TableGame.Seat caster && spell.TableInteraction.Kind is not (TableRemoval.Kind.None or TableRemoval.Kind.Sweep))
        {
            if (target.Permanent is null)
            {
                target = caster.FindRemoval(spell);
            }

            if (target.Permanent is null)
            {
                return false;
            }
        }

        TakeFromOrigin(id);
        if (Driver.Finished || Driver.AnswerSpell(Card(id), id < CommanderCount))
        {
            return false;
        }

        target.Resolve();
        Resolve(id, free: free);
        return true;
    }

    internal void TakeFromOrigin(int id)
    {
        CardsTakenFromOrigin++;
        if (id < CommanderCount)
        {
            _casts[id]++;
        }
        else
        {
            Hand.Remove(id);
            _playableExile?.Remove(id);
        }

        CardType types = Card(id).Types;
        bool instantOrSorcery = (types & (CardType.Instant | CardType.Sorcery)) != 0;
        if (_triggers is not null)
        {
            Trigger trigger = Card(id).IsCreature ? Trigger.CreatureCast
                : (types & CardType.Spacecraft) != 0 ? Trigger.CreatureOrSpacecraftCast
                : instantOrSorcery ? Trigger.InstantOrSorceryCast : Trigger.NoncreatureCast;
            Fire(trigger);
            return;
        }

        Fire(Trigger.SpellCast);
        if (instantOrSorcery)
        {
            Fire(Trigger.InstantOrSorceryCast);
        }

        if (!Card(id).IsCreature)
        {
            Fire(Trigger.NoncreatureCast);
        }
    }

    internal void Resolve(int id, bool entersTapped = false, bool free = false, int charge = 0, int powerCounters = 0)
    {
        GoldfishCard card = Card(id);
        Permanent? permanent = null;
        if (card.IsPermanent)
        {
            permanent = new Permanent(card, id, Driver.Turn, false, entersTapped, card.Power);
            permanent.Charge = charge;
            permanent.PowerCounters = powerCounters;
            permanent.Power += powerCounters;
            GoldfishStation.AddEntryCharge(this, permanent);
            Board.Add(permanent);
            if (IsCommander(id))
            {
                CommanderInPlay[id] = true;
            }
        }

        if (permanent?.Creature == true)
        {
            CreatureEntered(permanent);
        }

        Mana.Float(card.RitualMana);
        GoldfishEffects.Apply(this, card, Trigger.Resolution, permanent, free: free);
        Policy.Search.Resolve(card, charge: permanent?.Charge ?? 0, free: free);
        if (permanent is not null)
        {
            FireSourceEvent(permanent, Trigger.EntersAndUpkeep);
            if (permanent.Charge > 0)
            {
                FireFirstCharge(permanent);
            }

            CommanderEnteredOrAttacked(permanent);
        }

        if (Driver is TableGame.Seat table)
        {
            if (card.TableInteraction.Kind == TableRemoval.Kind.Sweep && !Driver.Finished)
            {
                table.Sweep(card.TableInteraction);
            }
        }
        else if (!card.IsPermanent && card.IsSweeper && !Driver.Finished)
        {
            Driver.SweepBattlefield();
        }
    }

    internal Permanent CopyAttacking(Permanent original)
    {
        GoldfishCard card = original.Card;
        var copy = new Permanent(card, -1, Driver.Turn, false, true, card.Power) { LeavesAfterCombat = true };
        GoldfishStation.AddEntryCharge(this, copy);
        Board.Add(copy);
        CreatureEntered(copy);
        GoldfishEffects.Apply(this, card, Trigger.Resolution, copy);
        Policy.Search.Resolve(card, charge: copy.Charge);
        return copy;
    }

    internal bool Protect(Answer allowed, bool stopWin = false)
    {
        int best = -1;
        foreach (int id in Hand)
        {
            GoldfishCard card = Card(id);
            if (!card.IsPermanent
                && ((card.Answers & allowed) != 0 || (stopWin && card.IsInstantSpeed && card.IsTargetedRemoval))
                && (best < 0 || Policy.Compare(id, best) < 0)
                && Mana.Pay(card.CastingCost, spend: false, effectLife: GoldfishPolicy.LifeLoss(card)))
            {
                best = id;
            }
        }

        if (best < 0)
        {
            return false;
        }

        GoldfishCard answer = Card(best);
        if ((answer.Answers & allowed) == 0
            && PolicyRandom.NextDouble() >= PodRules.ComboRemovalChance)
        {
            return false;
        }

        if (!Mana.Pay(answer.CastingCost, effectLife: GoldfishPolicy.LifeLoss(answer)))
        {
            return false;
        }

        TakeFromOrigin(best);
        Resolve(best);
        return true;
    }

    internal void Fire(Trigger trigger)
    {
        if (_triggers is not null)
        {
            QueueTrigger(trigger);
            ResolveTriggers();
            return;
        }

        if (trigger >= Trigger.CreatureDies)
        {
            return;
        }

        // A token created by an effect was not present when the event occurred.
        int count = Board.Count;
        for (int i = 0; i < count && !Driver.Finished; i++)
        {
            Permanent source = Board[i];
            if (!source.Land)
            {
                GoldfishEffects.Apply(this, source.Card, trigger, source);
            }
        }
    }

    internal Permanent? RemovalTarget()
    {
        Permanent? best = null;
        foreach (Permanent permanent in Board)
        {
            if (permanent.Land || (!permanent.Creature && permanent.Card.PermanentMana.Amount == 0
                && permanent.Card.Effects.Count == 0 && permanent.Card.Station is null && !Policy.IsPiece(permanent.Id)))
            {
                continue;
            }

            if (best is null || GoldfishStation.Threat(permanent) > GoldfishStation.Threat(best)
                || (GoldfishStation.Threat(permanent) == GoldfishStation.Threat(best) && Policy.Compare(permanent.Id, best.Id) < 0))
            {
                best = permanent;
            }
        }

        return best;
    }

    internal void Remove(Permanent permanent)
    {
        if (BatchDeaths && permanent.Creature)
        {
            RemoveCreatures([permanent]);
        }
        else
        {
            RemoveFromBoard(permanent);
        }
    }

    internal void RemoveFromBoard(Permanent permanent)
    {
        Board.Remove(permanent);
        permanent.Removed = true;
        if (IsCommander(permanent.Id))
        {
            CommanderInPlay[permanent.Id] = false;
            Driver.RecordCommanderRemoval();
        }
    }

    internal void SweepCreatures()
    {
        if (BatchDeaths)
        {
            RemoveCreatures(Board.Where(permanent => permanent.Creature).ToArray());
            return;
        }

        for (int i = Board.Count - 1; i >= 0; i--)
        {
            if (Board[i].Creature)
            {
                Remove(Board[i]);
            }
        }
    }

    internal ReadOnlySpan<int> Library => _library.AsSpan(0, _remaining);

    internal void SetAside(int index)
    {
        Array.Copy(_library, index + 1, _library, index, --_remaining - index);
    }

    internal bool CanPlayLandFromTop() => _hasLandsFromTop && Board.Any(permanent =>
        !permanent.Land && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.LandsFromTop
            && permanent.IsActive(effect)));

    internal int TopCard => _remaining == 0 ? -1 : _library[_remaining - 1];

    internal void RemoveTop() => _remaining--;

    internal void PutOnTop(int id) => _library[_remaining++] = id;

    internal void Shuffle()
    {
        if (_script?.KeepDeckOrder != true)
        {
            _shuffle.Shuffle(_library.AsSpan(0, _remaining));
        }
    }
}
