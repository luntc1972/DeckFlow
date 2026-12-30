using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed class Permanent(GoldfishCard card, int id, int turn, bool land, bool tapped, int power, int? ownerTurns = null)
    {
        private readonly GoldfishCard _frontFace = card;
        private GoldfishCard? _transformedFace;
        private int? _startingToughness = card.Toughness;

        internal GoldfishCard Card => _transformedFace ?? _frontFace;
        internal int Id { get; } = id;
        internal int Entered { get; } = turn;
        internal int EnteredOnOwnerTurn { get; } = ownerTurns ?? turn;
        internal bool EchoPaid { get; set; }
        internal bool Land { get; } = land;
        internal bool Tapped { get; set; } = tapped;
        internal int FirstTapTurn { get; set; } = -1;
        internal int Charge { get; set; }
        internal bool IsActive(Effect effect) => Charge >= effect.MinimumCharge;
        internal bool Removed { get; set; }
        internal bool Creature => AnimatedBasePower.HasValue || (!Land && (LeavesAfterCombat || IsCreatureAtCharge(Card, Charge)));
        internal bool Artifact => (Card.Types & CardType.Artifact) != 0;
        internal int? AnimatedBasePower { get; set; }
        internal GoldfishTokenType? ResourceToken { get; init; }
        internal static bool IsCreatureAtCharge(GoldfishCard card, int charge) =>
            card.IsCreature || (card.Station?.CreatureTier is int tier && charge >= tier);
        internal int Power { get; set; } = power;
        internal int PowerCounters { get; set; }
        internal int ForeshadowCounters { get; set; }
        internal int LoyaltyCounters { get; set; } = card.StartingLoyalty ?? 0;
        internal int LastChargeTurn { get; set; } = -1;
        internal int LastHistoricCastTurn { get; set; } = -1;
        internal int LastBelladonnaTurn { get; set; } = -1;
        internal int BelladonnaResolutions { get; set; }
        internal bool TemporaryUnblockable { get; set; }
        internal int LastHistoricPlayTurn { get; set; } = -1;
        internal int TemporaryPower { get; set; }
        internal int? BaseToughness
        {
            get => _transformedFace?.Toughness ?? _startingToughness;
            init => _startingToughness = value;
        }
        internal int StartingPower { get; } = power;
        internal int TemporaryToughness { get; set; }
        internal bool TemporaryIndestructible { get; set; }
        internal bool TemporaryTrample { get; set; }

        internal bool HasTrample => TemporaryTrample || (Card.TrampleCharge is int charge && Charge >= charge);

        internal void SetFace(GoldfishCard? face)
        {
            if (_transformedFace != face)
            {
                Power += (face ?? _frontFace).Power - Card.Power;
                _transformedFace = face;
            }
        }
        internal int ToughnessAdjustment { get; set; }
        internal bool LeavesAtEndOfTurn { get; init; }
        internal bool LeavesAfterCombat { get; init; }
    }

    private readonly IReadOnlyList<GoldfishCard> _cards;
    private readonly int[] _library;
    private readonly GoldfishHealthRecorder? _health;
    private readonly bool _playLeftovers;
    private readonly bool _hasLandsFromTop;
    private readonly bool _hasHistoricFromTop;
    private static readonly Cost FreeCost = new();
    private readonly bool _hasFirstTapUntap;
    private long _tapCounterBonus;
    private readonly bool _hasCostReducers;
    private bool _inOwnTurn;
    private readonly bool _hasUntappedLands;
    private readonly bool _hasCommanderEvents;
    private readonly bool _hasFirstChargeEvents;
    private readonly List<int>? _playableExile;
    private List<int>? _warpedExile;
    private readonly int[] _casts;
    private readonly Random _shuffle;
    private readonly GoldfishScript? _script;
    private int _remaining;
    private int _lastTurn;
    internal int SpellsCastThisTurn { get; private set; }
    internal int NoncreatureSpellsCastThisTurn { get; private set; }
    internal int NonartifactSpellsCastThisTurn { get; private set; }
    private readonly int _approximationSeed;
    private Random? _approximation;

    private Random ApproximationRandom => _approximation ??= new Random(_approximationSeed);

    internal GoldfishPlayer(IGoldfishDriver driver, GoldfishDeck deck, Random shuffle, Random policy, int approximationSeed,
        GoldfishScript? script, GoldfishTriggerQueue? triggers = null, GoldfishHealthRecorder? health = null, bool playLeftovers = false, GoldfishChooser? chooser = null)
    {
        Driver = driver;
        _approximationSeed = approximationSeed;
        _health = health;
        _playLeftovers = playLeftovers;
        GoldfishDeckFacts facts = deck.Facts;
        HasWalkingBallista = facts.HasWalkingBallista;
        _hasMarthaClueEvasion = facts.HasMarthaClueEvasion;
        _hasTokenEvents = facts.HasTokenEvents;
        _hasDiscardEvents = facts.HasDiscardEvents;
        HasSkirgeMana = facts.HasSkirgeMana;
        HasBogWitchMana = facts.HasBogWitchMana;
        _trackArtifactTokens = facts.TracksArtifactTokens;
        _hasArtifactTokenReplacement = facts.HasArtifactTokenReplacement;
        _hasAnyTokenEvents = facts.HasAnyTokenEvents;
        _hasHistoricCastEvents = facts.HasHistoricCastEvents;
        _hasAltarEntryEvents = facts.HasAltarEntryEvents;
        HasTokenGreenMana = facts.HasTokenGreenMana;
        _hasTookFoodReplacement = facts.HasTookFoodReplacement;
        _hasFirstTapUntap = facts.HasFirstTapUntap;
        HasCounterRules = facts.HasCounterRules;
        _hasCostReducers = facts.HasCostReducers;
        HasOpponentCastEvents = facts.HasOpponentCastEvents;
        HasOpponentDrawEvents = facts.HasOpponentDrawEvents;
        _hasLegendaryCastEvents = facts.HasLegendaryCastEvents;
        HasTokenBatchEvents = facts.HasTokenBatchEvents;
        _hasWinotaAttack = facts.HasWinotaAttack;
        _hasNontokenCreatureEntryEvents = facts.HasNontokenCreatureEntryEvents;
        _cards = facts.Cards;
        _hasCommanderEvents = facts.HasCommanderEvents;
        _hasFirstChargeEvents = facts.HasFirstChargeEvents;
        if (facts.HasPlayableExile)
        {
            _playableExile = new();
        }

        _triggers = triggers;
        if (_triggers is null && facts.NeedsTriggerQueue)
        {
            _triggers = new();
        }

        _hasAdditionalLands = facts.HasAdditionalLands;
        _hasUntappedLands = facts.HasUntappedLands;
        HasLegendaryCreatureMana = facts.HasLegendaryCreatureMana;
        HasArtifactBlueMana = facts.HasArtifactBlueMana;
        HasConvoke = facts.HasConvoke;
        HasWarp = facts.HasWarp;
        HasCycling = facts.HasCycling;
        HasFreeWithCommander = facts.HasFreeWithCommander;
        HasCreatureTapActivations = facts.HasCreatureTapActivations;
        _hasLandsFromTop = facts.HasLandsFromTop;
        _hasHistoricFromTop = facts.HasHistoricFromTop;
        HasCombatKeywords = facts.HasCombatKeywords;
        HasActivations = facts.HasActivations;
        BatchDeaths = facts.BatchDeaths;
        _casts = new int[deck.Commanders.Count];
        _library = new int[deck.Library.Count];
        _shuffle = shuffle;
        _script = script;
        PolicyRandom = policy;
        Mana = new GoldfishMana(this);
        Policy = new GoldfishPolicy(this, driver is TableGame.Seat ? facts.TableComboAttempts : facts.ComboAttempts,
            deck.BreakTiesBySlot, chooser);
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
    internal bool HasWalkingBallista { get; }

    internal bool IsFirstCommanderCast(int id) => id < CommanderCount && _casts[id] == 0;

    private int Tax(int id) => id < CommanderCount ? _casts[id] * PodRules.CommanderTax : 0;

    internal bool CastsFreeWithCommander(GoldfishCard card) =>
        card.FreeWithCommander && (CommanderInPlay[0] || CommanderInPlay[1]);

    internal bool PaysNoManaWithCommander(int id) => CastsFreeWithCommander(Card(id)) && Tax(id) == 0;

    internal IEnumerable<int> HandWithFreeAnswersFirst() =>
        HasFreeWithCommander ? Hand.OrderByDescending(PaysNoManaWithCommander) : Hand;

    internal Cost CostToPay(int id, out int tax) => CostToPay(id, out tax, out _);

    internal static double ManaNeeded(Cost cost, int tax) =>
        cost.Generic + cost.Symbols.Count + tax;

    internal static double ManaNeeded(GoldfishCard card, Cost cost, int tax, bool discounted) =>
        discounted ? ManaNeeded(cost, tax) : card.ManaValue + tax;

    /// <summary>Checks the proposed origin against table rules before paying a cost or casting for free.</summary>
    internal bool MayCast(int id, bool fromTop = false) =>
        !Driver.ChecksCastingRestrictions || Driver.MayCastSpell(Card(id), !fromTop && Hand.Contains(id));

    internal Cost CostToPay(int id, out int tax, out bool discounted, int walkingBallistaX = 1, Cost? alternativeCost = null)
    {
        discounted = false;
        GoldfishCard card = Card(id);
        Cost cost = alternativeCost ?? card.CastingCost;
        if (card.IsLegendary)
        {
            cost = cost with { LegendarySpell = true };
        }
        if (alternativeCost is null && Driver is TableGame.Seat && TableGame.IsWalkingBallista(card))
        {
            cost = cost with { HasX = false, Generic = 2 * walkingBallistaX };
            discounted = true;
        }

        tax = Tax(id);
        if (!MayCast(id))
        {
            return cost with { IsPayable = false };
        }

        if (alternativeCost is null && CastsFreeWithCommander(card))
        {
            discounted = true;
            return FreeCost;
        }

        if (!_hasCostReducers || cost.Generic + tax == 0)
        {
            return cost;
        }

        int generic = cost.Generic + tax;
        foreach (Permanent source in Board)
        {
            if (!source.Card.HasCostReducer)
            {
                continue;
            }

            foreach (Effect effect in source.Card.Effects)
            {
                if (effect.Kind == EffectKind.SpellsCostLess && effect.Trigger == Trigger.Continuous
                    && source.IsActive(effect) && MatchesSpell(effect.SpellFilter, card))
                {
                    generic = Math.Max(0, generic - effect.Amount);
                }
            }
        }

        if (generic == cost.Generic + tax)
        {
            return cost;
        }

        discounted = true;
        tax = 0;
        return cost with { Generic = generic };
    }

    private static bool MatchesSpell(GoldfishSpellFilter filter, GoldfishCard card) => filter switch
    {
        GoldfishSpellFilter.All => true,
        GoldfishSpellFilter.Creature => card.IsCreature,
        GoldfishSpellFilter.Noncreature => !card.IsCreature,
        GoldfishSpellFilter.Artifact => (card.Types & CardType.Artifact) != 0,
        GoldfishSpellFilter.Instant => (card.Types & CardType.Instant) != 0,
        GoldfishSpellFilter.Sorcery => (card.Types & CardType.Sorcery) != 0,
        GoldfishSpellFilter.InstantOrSorcery => card.IsInstantOrSorcerySpell,
        _ => false,
    };

    internal bool HasCombatKeywords { get; }
    internal bool HasCreatureTapActivations { get; }
    internal bool HasTokenGreenMana { get; }
    internal bool HasCounterRules { get; }
    internal bool HasCycling { get; }
    private bool HasFreeWithCommander { get; }
    private bool HasWarp { get; }
    internal IReadOnlyList<int> WarpedExile => _warpedExile is null ? Array.Empty<int>() : _warpedExile;
    internal bool HasConvoke { get; }
    internal bool HasLegendaryCreatureMana { get; }

    internal bool HasArtifactBlueMana { get; }
    internal bool AfterCombat { get; private set; }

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
                || Policy.KeepOpeningHand(bottoms))
            {
                for (int i = 0; i < bottoms; i++)
                {
                    int id = Policy.Discard();
                    Array.Copy(_library, 0, _library, 1, _remaining++);
                    _library[0] = id;
                }

                MulliganBottomCount = bottoms;
                _health?.Open(this, _library.AsSpan(0, _remaining));
                return;
            }
        }
    }

    internal void TakeTurn()
    {
        BeginTriggerTurn();
        _health?.StartTurn(Driver.Turn);
        StartOwnTurn();
        if (!Driver.Finished)
        {
            PlayOwnTurn();
            EndTurnState();
            _health?.BeforeDiscard(this);
            DiscardToHandSize();
            _health?.AfterDiscard(this);
        }
    }

    private bool IsFirstCreatureTap(Permanent permanent) =>
        _hasFirstTapUntap && _inOwnTurn && permanent.Creature && !permanent.Tapped
        && permanent.FirstTapTurn != Driver.Turn;

    internal bool TapIsFree(Permanent permanent) =>
        IsFirstCreatureTap(permanent) && Board.Any(source => source.Card.UntapsFirstTap);

    internal void Tap(Permanent permanent)
    {
        if (HasCounterRules && !permanent.Tapped)
        {
            _tapCounterBonus += permanent.Card.TapCounterBonus;
        }

        if (IsFirstCreatureTap(permanent))
        {
            permanent.FirstTapTurn = Driver.Turn;
            if (Board.Any(source => source.Card.UntapsFirstTap))
            {
                return;
            }
        }

        permanent.Tapped = true;
    }

    internal void StartOwnTurn()
    {
        _tapCounterBonus = 0;
        _inOwnTurn = true;
        Policy.StartTurn();
        AfterCombat = false;
        _lastTurn = Driver.Turn;
        _ralInstantSorceryCasts = 0;
        foreach (Permanent permanent in Board)
        {
            permanent.Tapped = false;
            permanent.SetFace(null);
        }

        Fire(Trigger.TurnStart);
    }

    internal void PlayOwnTurn()
    {
        Driver.SetMainPhase(false);
        Draw(1);
        Driver.SetMainPhase(true);
        Driver.AfterDraw();

        int landPlays = !Driver.Finished && Policy.PlayLand() ? 1 : 0;
        _health?.AfterFirstLand(this);
        GoldfishCastResult castResult = GoldfishCastResult.None;
        while (!Driver.Finished)
        {
            PlayAdditionalLands(ref landPlays);
            if (Driver.Finished || (castResult = Policy.CastNext()) != GoldfishCastResult.Progress)
            {
                break;
            }
        }

        Permanent? warped = null;
        if (!Driver.Finished)
        {
            if (HasWarp && castResult != GoldfishCastResult.Hold)
            {
                warped = Policy.Warp();
            }

            Policy.Activate();
        }

        if (!Driver.Finished)
        {
            GoldfishStation.Play(this, beforeCombat: true);
            PlayAdditionalLands(ref landPlays);
            UseClueForMartha();
            Driver.SetMainPhase(false);
            GoldfishCombat.Attack(this);
            Driver.SetMainPhase(true);
        }

        if (!Driver.Finished)
        {
            GoldfishStation.Play(this, beforeCombat: false);
            AfterCombat = true;
            Policy.ActivateCreatureTaps();
            while (!Driver.Finished && CastAfterCombat())
            {
                PlayAdditionalLands(ref landPlays);
            }
            PlayAdditionalLands(ref landPlays);
            while (_playableExile is { Count: > 0 } && !Driver.Finished && Policy.CastNext(exileOnly: true) == GoldfishCastResult.Progress)
            {
                PlayAdditionalLands(ref landPlays);
            }
            UseClues();
            UseTokens(GoldfishTokenType.Blood);
            Policy.Cycle(landPlays > 0);
            if (_playLeftovers)
            {
                GoldfishLeftovers.Play(this);
            }
            UseTokens(GoldfishTokenType.Food);
            if (HasWalkingBallista && Driver is TableGame.Seat seat)
            {
                seat.GrowWalkingBallista();
            }

            Driver.SetMainPhase(false);
            if (warped is { Removed: false } && Board.Contains(warped))
            {
                RemoveFromBoard(warped);
                (_warpedExile ??= []).Add(warped.Id);
            }

            Fire(Trigger.EndStep);
        }
    }

    private bool CastAfterCombat()
    {
        GoldfishCastResult result = HasLegendaryCreatureMana && Mana.CanTapLegendaryCreature
            ? Policy.CastNext()
            : GoldfishCastResult.None;
        return result == GoldfishCastResult.Progress || (result == GoldfishCastResult.None
            && HasConvoke && Policy.CastNext(convokeOnly: true) == GoldfishCastResult.Progress);
    }

    internal void EndTurnState()
    {
        _tapCounterBonus = 0;
        _inOwnTurn = false;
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
                permanent.TemporaryIndestructible = false;
                permanent.AnimatedBasePower = null;
                permanent.TemporaryTrample = false;
                permanent.TemporaryUnblockable = false;
            }
        }
    }

    internal void LeaveTable()
    {
        Board.Clear();
        Hand.Clear();
        _warpedExile?.Clear();
        _remaining = 0;
    }

    internal void DiscardToHandSize()
    {
        while (Hand.Count > PodRules.HandSize)
        {
            DiscardCards(Hand.Count - PodRules.HandSize);
        }
    }

    internal void Draw(int count, bool opening = false, int lifeLoss = 0)
    {
        int drawn = 0;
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

            int id = _library[--_remaining];
            RecordSlotAccess(id);
            Hand.Add(id);
            if (!opening)
            {
                drawn++;
                _health?.SeeCard();
                if (_triggers is not null)
                {
                    bool second = ++_cardsDrawn == 2;
                    QueueTrigger(second ? Trigger.SecondCardDrawn : Trigger.CardDrawn);
                }
            }
        }

        if (drawn > 0)
        {
            Driver.CardsDrawn(drawn);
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
            RemoveTop();
            EnterLand(id, forceTapped: true);
        }
        else
        {
            if (allowFreeCast && Policy.WantsFreeCast(id, card) && card.ManaValue <= Policy.DistinctLandNames())
            {
                Cast(id, free: true, fromTop: true);
            }

            if (_remaining > 0 && _library[_remaining - 1] == id)
            {
                Draw(1);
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

        var land = new Permanent(card, id, Driver.Turn, true, tapped, 0, Driver.OwnTurns);
        Board.Add(land);
        QueueAltarEntries(land);
        Fire(Trigger.Landfall);
    }

    internal bool Cast(int id, bool free = false, TableRemoval.Target target = default, bool paidSweep = false,
        bool fromTop = false, Permanent? historicPermission = null, int walkingBallistaX = 1)
    {
        if (Driver.Finished || !MayCast(id, fromTop || historicPermission is not null) || Driver.Life <= GoldfishPolicy.LifeLoss(this, id)
            || ((fromTop || historicPermission is not null) && id != TopCard)
            || (historicPermission is not null && HistoricTopSource(id) != historicPermission)
            || (free && target.Removal.Kind == TableRemoval.Kind.OpponentsBounce))
        {
            return false;
        }

        GoldfishCard spell = Card(id);
        GoldfishCard stackSpell = Mana.ApplyPaidSpellProtection(spell, free);
        if (!Driver.ChooseInteraction(spell, ref target, paidSweep))
        {
            return false;
        }

        using var castScope = Driver.DeferCastTriggers();
        if (fromTop || historicPermission is not null)
        {
            TakeTopForPlay(historicPermission);
        }

        TakeFromOrigin(id);
        if (historicPermission is not null)
        {
            MakeTokens(GoldfishTokenType.Food, 1);
        }

        bool ballista = Driver is TableGame.Seat && TableGame.IsWalkingBallista(spell);
        int counters = ballista && !free ? walkingBallistaX : 0;
        if (counters > 0)
        {
            stackSpell = stackSpell with { ManaValue = 2 * counters };
        }

        if (Driver.Finished || Driver.AnswerSpell(stackSpell, id < CommanderCount, target))
        {
            return false;
        }

        target.Resolve();
        Resolve(id, free: free, powerCounters: counters);
        return true;
    }

    internal void TakeFromOrigin(int id)
    {
        CardsTakenFromOrigin++;
        GoldfishCard card = Card(id);
        SpellsCastThisTurn++;
        NoncreatureSpellsCastThisTurn += card.IsCreature ? 0 : 1;
        NonartifactSpellsCastThisTurn += card.Types.HasFlag(CardType.Artifact) ? 0 : 1;
        if (id < CommanderCount)
        {
            _casts[id]++;
        }
        else
        {
            Hand.Remove(id);
            _playableExile?.Remove(id);
            _warpedExile?.Remove(id);
        }

        CardType types = card.Types;
        bool instantOrSorcery = card.IsInstantOrSorcerySpell;
        if (instantOrSorcery && _inOwnTurn)
        {
            _ralInstantSorceryCasts++;
        }

        Driver.SpellCast();
        if (_triggers is not null)
        {
            Trigger trigger = card.IsCreature ? Trigger.CreatureCast
                : (types & CardType.Spacecraft) != 0 ? Trigger.CreatureOrSpacecraftCast
                : instantOrSorcery ? Trigger.InstantOrSorceryCast : Trigger.NoncreatureCast;
            if (_hasLegendaryCastEvents && card.IsLegendary && !card.IsLand)
            {
                QueueTrigger(trigger);
                QueueTrigger(Trigger.LegendarySpellCast);
                ResolveTriggers();
            }
            else
            {
                Fire(trigger);
            }

            if (_hasHistoricCastEvents && card.IsHistoric)
            {
                Fire(Trigger.HistoricCastOnceEachTurn);
            }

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

    internal int ResolveAmount(GoldfishApproximation approximation, Permanent? source)
    {
        int input = approximation.Input switch
        {
            GoldfishApproximationInput.TurnsInPlay => source is null ? 0 : Driver.OwnTurns - source.EnteredOnOwnerTurn,
            GoldfishApproximationInput.Artifacts => Board.Count(permanent => permanent.Card.Types.HasFlag(CardType.Artifact)),
            GoldfishApproximationInput.Creatures => Board.Count(permanent => permanent.Creature),
            GoldfishApproximationInput.Lands => Board.Count(permanent => permanent.Land),
            GoldfishApproximationInput.SpellsCastThisTurn => SpellsCastThisTurn,
            GoldfishApproximationInput.LivingOpponents => Driver.LivingOpponents,
            _ => 0,
        };
        return approximation.Resolve(input, ApproximationRandom);
    }

    internal void Resolve(int id, bool entersTapped = false, bool free = false, int charge = 0, int powerCounters = 0) =>
        ResolvePlacement(id, entersTapped, free, charge, powerCounters);

    private Permanent? ResolvePlacement(int id, bool entersTapped = false, bool free = false, int charge = 0,
        int powerCounters = 0, bool indestructible = false)
    {
        GoldfishCard card = Card(id);
        Permanent? permanent = null;
        if (card.IsPermanent)
        {
            permanent = new Permanent(card, id, Driver.Turn, false, entersTapped, card.Power, Driver.OwnTurns)
            {
                TemporaryIndestructible = indestructible,
            };
            GoldfishStation.AddEntryCharge(this, permanent, charge);
            GoldfishEffects.AddPowerCounters(this, permanent, powerCounters);
            Board.Add(permanent);
            if (IsCommander(id))
            {
                CommanderInPlay[id] = true;
            }
        }

        if (permanent?.Creature == true)
        {
            CreatureEntered(permanent);
            if (Driver is TableGame.Seat && TableGame.IsWalkingBallista(card) && TableGame.BallistaToughness(permanent) <= 0)
            {
                RemoveCreatures([permanent]);
            }
        }

        if (permanent is { Creature: false } && QueueAltarEntries(permanent))
        {
            ResolveTriggers();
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

        Driver.ResolveSweep(card);
        return permanent;
    }

    internal bool FiresOnEntry(GoldfishCard card, Effect effect, ref int? entryCharge, bool isCommander)
    {
        if (effect.Approximation is null)
        {
            return false;
        }

        Trigger trigger = effect.Trigger;
        bool fires = GoldfishEffects.Matches(trigger, Trigger.Resolution)
            || GoldfishEffects.Matches(trigger, Trigger.EntersAndUpkeep)
            || (isCommander && GoldfishEffects.Matches(trigger, Trigger.CommanderEntersOrAttacks))
            || (card.IsCreature && GoldfishEffects.Matches(trigger, Trigger.CreatureEnters));
        if (!fires && effect.Kind == EffectKind.LifeLoss && card.Station is { } station
            && (trigger == Trigger.FirstCharge || (trigger == Trigger.CreatureEnters && station.CreatureTier is not null)))
        {
            entryCharge ??= GoldfishStation.EntryCharge(this, card);
            fires = trigger == Trigger.FirstCharge
                ? entryCharge.Value > 0
                : Permanent.IsCreatureAtCharge(card, entryCharge.Value);
        }

        if (!fires || effect.MinimumCharge <= 0)
        {
            return fires;
        }

        entryCharge ??= card.Station is null ? 0 : GoldfishStation.EntryCharge(this, card);
        return entryCharge.Value >= effect.MinimumCharge;
    }

    internal Permanent CopyAttacking(Permanent original, bool deferTokenBatch = false)
    {
        GoldfishCard card = original.Card;
        var copy = new Permanent(card, -1, Driver.Turn, false, true, card.Power, Driver.OwnTurns) { LeavesAfterCombat = true };
        GoldfishStation.AddEntryCharge(this, copy);
        int extraFood = TookFoodReplacementCount;
        Board.Add(copy);
        if (deferTokenBatch)
        {
            CreatureEntered(copy, isToken: true, deferTokenBatch: true);
        }
        else
        {
            CreatureTokenEntered(copy, extraFood);
        }

        GoldfishEffects.Apply(this, card, Trigger.Resolution, copy);
        Policy.Search.Resolve(card, charge: copy.Charge);
        return copy;
    }

    internal bool Protect(Answer allowed, bool stopWin = false)
    {
        // Only prioritize answers when a free card is in hand so other decks keep their recorded play.
        bool prioritize = HasFreeWithCommander && Hand.Any(PaysNoManaWithCommander);
        int best = -1;
        (bool NeedsRoll, bool PaysMana) bestPriority = default;
        foreach (int id in Hand)
        {
            GoldfishCard card = Card(id);
            bool needsRoll = (card.Answers & allowed) == 0;
            if (card.IsPermanent || (needsRoll && !(stopWin && card.IsInstantSpeed && card.IsTargetedRemoval)))
            {
                continue;
            }

            Cost cost = CostToPay(id, out int tax);
            var priority = (prioritize && needsRoll, prioritize && !PaysNoManaWithCommander(id));
            int order = priority.CompareTo(bestPriority);
            if ((best < 0 || order < 0 || (order == 0 && Policy.Compare(id, best) < 0))
                && Mana.Pay(cost, tax, spend: false, effectLife: GoldfishPolicy.LifeLoss(this, id)))
            {
                best = id;
                bestPriority = priority;
            }
        }

        if (best < 0)
        {
            return false;
        }

        if ((Card(best).Answers & allowed) == 0
            && PolicyRandom.NextDouble() >= PodRules.ComboRemovalChance)
        {
            return false;
        }

        if (!Mana.Pay(CostToPay(best, out int answerTax), answerTax, effectLife: GoldfishPolicy.LifeLoss(this, best)))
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
                && permanent.Card.Effects.Count == 0 && permanent.Card.Station is null
                && permanent.Card.CounterMultiplier <= 1 && !Policy.IsPiece(permanent.Id)))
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

    internal void ReturnToHand(Permanent permanent)
    {
        RemoveFromBoard(permanent);
        // The table pilot chooses the command zone for its commanders. Tokens cease to exist.
        if (permanent.Id >= CommanderCount)
        {
            Hand.Add(permanent.Id);
        }
    }

    internal int SweepCreatures()
    {
        if (BatchDeaths)
        {
            var creatures = Board.Where(permanent => permanent.Creature).ToArray();
            RemoveCreatures(creatures);
            return creatures.Length;
        }

        int destroyed = 0;
        for (int i = Board.Count - 1; i >= 0; i--)
        {
            if (Board[i].Creature)
            {
                Remove(Board[i]);
                destroyed++;
            }
        }

        return destroyed;
    }

    internal ReadOnlySpan<int> Library => _library.AsSpan(0, _remaining);
    internal int MulliganBottomCount { get; private set; }

    internal void SwapLibraryCards(int first, int second) =>
        (_library[first], _library[second]) = (_library[second], _library[first]);

    internal void SetAside(int index)
    {
        RecordSlotAccess(_library[index]);
        Array.Copy(_library, index + 1, _library, index, --_remaining - index);
    }

    internal bool CanPlayLandFromTop() => _hasLandsFromTop && Board.Any(permanent =>
        !permanent.Land && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.LandsFromTop
            && permanent.IsActive(effect)));

    internal Permanent? HistoricTopSource(int id)
    {
        if (!_hasHistoricFromTop || id < 0 || id != TopCard || !Card(id).IsHistoric)
        {
            return null;
        }

        return Board.Find(permanent => permanent.LastHistoricPlayTurn != Driver.Turn
            && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.HistoricFromTop && permanent.IsActive(effect)));
    }

    internal void PlayLandFromTop(int id, Permanent? historicPermission)
    {
        TakeTopForPlay(historicPermission);
        EnterLand(id);
        if (historicPermission is not null)
        {
            MakeTokens(GoldfishTokenType.Food, 1);
        }
    }

    private void TakeTopForPlay(Permanent? historicPermission)
    {
        RemoveTop();
        if (historicPermission is not null)
        {
            historicPermission.LastHistoricPlayTurn = Driver.Turn;
        }
    }

    internal int TopCard => _remaining == 0 ? -1 : _library[_remaining - 1];

    internal void RemoveTop()
    {
        RecordSlotAccess(TopCard);
        _remaining--;
    }

    internal GoldfishStatistics? SlotAccess { get; init; }

    internal int? MillComboSource { get; private set; }

    internal void MillFromTop(int count, int? comboSource = null)
    {
        if (_remaining > 0 && _remaining <= count)
        {
            MillComboSource = comboSource;
        }

        _remaining = Math.Max(0, _remaining - count);
    }

    internal void RecordSlotAccess(int id) => SlotAccess?.RecordSlotAccess(id, Driver.Turn);

    internal void PutOnTop(int id)
    {
        MillComboSource = null;
        _library[_remaining++] = id;
    }

    internal void Shuffle()
    {
        if (_script?.KeepDeckOrder != true)
        {
            _shuffle.Shuffle(_library.AsSpan(0, _remaining));
        }
    }
}
