using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Maintains one pilot's library, hand, battlefield, and turn state.</summary>
internal sealed partial class GoldfishPlayer
{
    /// <summary>Represents one battlefield object, with its card slot, current face, and counters.</summary>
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
        /// <summary>Checks whether a permanent has reached an effect's required charge tier.</summary>
        internal bool IsActive(Effect effect) => Charge >= effect.MinimumCharge;
        internal bool Removed { get; set; }
        internal bool Creature => AnimatedBasePower.HasValue || (!Land && (LeavesAfterCombat || IsCreatureAtCharge(Card, Charge)));
        internal bool Artifact => (Card.Types & CardType.Artifact) != 0;
        internal int? AnimatedBasePower { get; set; }
        internal GoldfishTokenType? ResourceToken { get; init; }
        /// <summary>Determines whether a printed or stationed permanent is a creature at the given charge.</summary>
        internal static bool IsCreatureAtCharge(GoldfishCard card, int charge) =>
            card.IsCreature || (card.Station?.CreatureTier is int tier && charge >= tier);
        internal GoldfishPlayer? ScalingController { get; init; }
        private int ScalingBonus => ScalingController is { } owner
            ? owner.ArtifactCount + (Card.Name == DoctorGnome ? owner.Board.Count(p => p.Creature && !p.Artifact) : 0)
            : 0;
        private int _power = power;
        internal int Power
        {
            get => _power + ScalingBonus;
            set => _power = value - ScalingBonus;
        }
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

        /// <summary>Changes the displayed face and adjusts power by the difference in printed power.</summary>
        internal void SetFace(GoldfishCard? face)
        {
            if (_transformedFace != face)
            {
                Power += (face ?? _frontFace).Power - Card.Power;
                _transformedFace = face;
            }
        }
        private int _toughnessAdjustment;
        internal int ToughnessAdjustment
        {
            get => _toughnessAdjustment + ScalingBonus;
            set => _toughnessAdjustment = value - ScalingBonus;
        }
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
    /// <summary>The player's seat when the table watches rival end steps.</summary>
    private readonly TableGame.Seat? _endStepTableSeat;

    /// <summary>Whether this seat records draws and land entries for opponent count effects.</summary>
    private readonly bool _trackEndStepOpponentCounts;

    /// <summary>The last turn this player put a counter on a creature.</summary>
    private int _creatureCounterTurn = -1;

    /// <summary>The last turn a planeswalker entered under this player's control.</summary>
    private int _planeswalkerEntryTurn = -1;

    /// <summary>The turn to which the draw and land entry totals belong.</summary>
    private int _endStepCountTurn = -1;

    /// <summary>Cards drawn on the recorded turn, excluding the opening hand.</summary>
    private int _endStepDraws;

    /// <summary>Lands that entered under this player's control on the recorded turn.</summary>
    private int _endStepLandEntries;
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

    /// <summary>Creates the pilot with its deck facts, random streams, and play policy.</summary>
    internal GoldfishPlayer(IGoldfishDriver driver, GoldfishDeck deck, Random shuffle, Random policy, int approximationSeed,
        GoldfishScript? script, GoldfishTriggerQueue? triggers = null, GoldfishHealthRecorder? health = null, bool playLeftovers = false, GoldfishChooser? chooser = null)
    {
        Driver = driver;
        if (driver is TableGame.Seat seat)
        {
            _endStepTableSeat = seat.Game.HasAnyPlayerEndStepEvents ? seat : null;
            _trackEndStepOpponentCounts = seat.Game.HasEndStepOpponentCounts;
        }

        _approximationSeed = approximationSeed;
        _health = health;
        _playLeftovers = playLeftovers;
        GoldfishDeckFacts facts = deck.Facts;
        _models = facts;
        HasWalkingBallista = facts.HasWalkingBallista;
        _hasMarthaClueEvasion = facts.HasMarthaClueEvasion;
        _hasTokenEvents = facts.HasTokenEvents;
        _tracksDescend = facts.TracksDescend;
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
        if (facts.HasPlayableExile || facts.HasRalModels)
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

    /// <summary>Checks whether the slot belongs to a commander in this deck.</summary>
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

    /// <summary>Looks up the card represented by a deck slot.</summary>
    internal GoldfishCard Card(int id) => _cards[id];
    internal bool HasWalkingBallista { get; }

    /// <summary>Checks whether the commander has yet to be cast from its origin.</summary>
    internal bool IsFirstCommanderCast(int id) => id < CommanderCount && _casts[id] == 0;

    /// <summary>Returns the generic tax owed for prior casts of this commander.</summary>
    private int Tax(int id) => id < CommanderCount ? _casts[id] * PodRules.CommanderTax : 0;

    /// <summary>Checks whether the spell's commander-dependent free cast permission applies.</summary>
    internal bool CastsFreeWithCommander(GoldfishCard card) =>
        card.FreeWithCommander && (CommanderInPlay[0] || CommanderInPlay[1]);

    /// <summary>Checks whether a free cast permission also leaves no commander tax to pay.</summary>
    internal bool PaysNoManaWithCommander(int id) => CastsFreeWithCommander(Card(id)) && Tax(id) == 0;

    /// <summary>Enumerates hand slots with currently free answers ahead of the ordinary order.</summary>
    internal IEnumerable<int> HandWithFreeAnswersFirst() =>
        HasFreeWithCommander ? Hand.OrderByDescending(PaysNoManaWithCommander) : Hand;

    /// <summary>Gets the spell's effective cost and any separate commander tax.</summary>
    internal Cost CostToPay(int id, out int tax) => CostToPay(id, out tax, out _);

    /// <summary>Totals the generic, colored, and tax portions of a cost for planning.</summary>
    internal static double ManaNeeded(Cost cost, int tax) =>
        cost.Generic + cost.Symbols.Count + tax;

    /// <summary>Uses the effective payment after a discount and printed mana value otherwise.</summary>
    internal static double ManaNeeded(GoldfishCard card, Cost cost, int tax, bool discounted) =>
        discounted ? ManaNeeded(cost, tax) : card.ManaValue + tax;

    /// <summary>Checks the proposed origin against table rules before paying a cost or casting for free.</summary>
    internal bool MayCast(int id, bool fromTop = false) =>
        (!HasManaModels || CanCastManaModel(id)) && CanCastCounsel(id)
        && (!Driver.ChecksCastingRestrictions || Driver.MayCastSpell(Card(id), !fromTop && Hand.Contains(id)));

    /// <summary>Checks table restrictions for a line of casts before its first payment.</summary>
    internal bool MayCastSequence(ReadOnlySpan<int> spells) =>
        MayCastSequence(spells, default, default).SpellsAllowed;

    /// <summary>Checks the ritual prefix and its payoff against the battlefield at each cast.</summary>
    internal (bool SpellsAllowed, bool FollowupAllowed) MayCastSequence(ReadOnlySpan<int> spells,
        ReadOnlySpan<int> followup, ReadOnlySpan<Permanent> victims)
    {
        bool restricted = Driver.ChecksCastingRestrictions;
        if (!restricted && victims.IsEmpty)
        {
            return (true, true);
        }

        // Without table rules, only the payoff's sacrifice requirements can have changed.
        int sacrifices = restricted ? 0 : victims.Length;
        var earlier = (Spells: 0, Noncreature: 0, Nonartifact: 0);
        for (int index = restricted ? 0 : spells.Length; index < spells.Length + followup.Length; index++)
        {
            bool isFollowup = index >= spells.Length;
            int id = isFollowup ? followup[index - spells.Length] : spells[index];
            GoldfishCard card = Card(id);
            ReadOnlySpan<Permanent> sacrificed = victims[..sacrifices];
            if (restricted && !Driver.MayCastSpell(card, Hand.Contains(id), earlier, sacrificed))
            {
                return (isFollowup, false);
            }

            if (isFollowup && !sacrificed.IsEmpty && (!CanPayCounselSacrifice(card, sacrificed)
                || (restricted && !CanCastManaModel(id, sacrificed))))
            {
                return (true, false);
            }

            // A victim still imposes its rule on the ritual that sacrifices it.
            if (!isFollowup && sacrifices < victims.Length && card.Name == "Culling the Weak")
            {
                sacrifices++;
            }

            earlier.Spells++;
            earlier.Noncreature += card.IsCreature ? 0 : 1;
            earlier.Nonartifact += card.Types.HasFlag(CardType.Artifact) ? 0 : 1;
        }

        return (true, true);
    }

    /// <summary>Resolves alternative costs, Ballista's chosen X, commander tax, and eligible reductions.</summary>
    internal Cost CostToPay(int id, out int tax, out bool discounted, int walkingBallistaX = 1, Cost? alternativeCost = null,
        double? forecastLife = null)
    {
        discounted = false;
        GoldfishCard card = Card(id);
        Cost? flashback = FlashbackCost(id, card);
        Cost cost = alternativeCost ?? flashback ?? card.CastingCost;
        discounted |= flashback is not null;
        if (alternativeCost is null && _models.HasCounselModels)
        {
            cost = CounselCost(card, cost, forecastLife);
        }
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

        if (_models.HasRalModels && cost.Generic > 0 && RalBlueDiscount(card) is int reduction && reduction > 0)
        {
            cost = cost with { Generic = Math.Max(0, cost.Generic - reduction) };
            discounted = true;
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

    /// <summary>Checks whether a spell's characteristics meet a cost reducer's filter.</summary>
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

    /// <summary>Checks whether the permanent can act through summoning sickness.</summary>
    internal bool Ready(Permanent permanent) => !permanent.Creature
        || permanent.Card.HasHaste || (_models.HasSpockModels && SpockHaste(permanent)) || permanent.Entered < _lastTurn;
    /// <summary>Uses the scripted combat roll when supplied and the pilot's random stream otherwise.</summary>
    internal double CombatRoll() => _script?.CombatRoll?.Invoke() ?? PolicyRandom.NextDouble();

    /// <summary>Builds and shuffles the library, then chooses an opening hand and bottoms mulligan cards.</summary>
    internal void Open()
    {
        for (int mulligans = 0; ; mulligans++)
        {
            _remaining = _library.Length;
            for (int i = 0; i < _library.Length; i++)
            {
                _library[i] = CommanderCount + _library.Length - i - 1;
            }

            Shuffle(searchedLibrary: false);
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

    /// <summary>Runs a pilot turn with trigger setup, ordinary play, and cleanup.</summary>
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

    /// <summary>Identifies an untapped creature's first eligible tap on its controller's turn.</summary>
    private bool IsFirstCreatureTap(Permanent permanent) =>
        _hasFirstTapUntap && _inOwnTurn && permanent.Creature && !permanent.Tapped
        && permanent.FirstTapTurn != Driver.Turn;

    /// <summary>Checks whether the first-tap effect can leave this creature untapped.</summary>
    internal bool TapIsFree(Permanent permanent) =>
        IsFirstCreatureTap(permanent) && Board.Any(source => source.Card.UntapsFirstTap);

    /// <summary>Marks a permanent tapped and applies supported first-tap and tap-counter effects.</summary>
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

    /// <summary>Starts the pilot's turn, untaps its permanents, and fires upkeep effects.</summary>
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

        if (Driver is TableGame.Seat seat && seat.Game.HasAnyPlayerUpkeepEvents && !Driver.Finished)
        {
            QueueTrigger(Trigger.TurnStart);
            QueueRivalTriggers(seat, Trigger.TurnStart);
            ResolveTriggers();
        }
        else
        {
            Fire(Trigger.TurnStart);
        }

        StartCardModels();
    }

    /// <summary>Runs draw, precombat and postcombat main phases, combat, and end-step effects.</summary>
    internal void PlayOwnTurn()
    {
        Driver.SetMainPhase(false);
        Draw(1);
        Driver.SetMainPhase(true);
        Driver.AfterDraw();
        if (_models.HasCounselModels && !Driver.Finished)
        {
            StartCounselMain();
        }
        if (_models.HasDoctorModels)
        {
            MainDoctor();
        }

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
            UseFoodAfterCombat();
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

            FireEndStep();
            EndCardModels();
        }
    }

    /// <summary>Attempts the supported postcombat casts that can use newly available creature mana.</summary>
    private bool CastAfterCombat()
    {
        GoldfishCastResult result = HasLegendaryCreatureMana && Mana.CanTapLegendaryCreature
            ? Policy.CastNext()
            : GoldfishCastResult.None;
        return result == GoldfishCastResult.Progress || (result == GoldfishCastResult.None
            && !Driver.Finished && HasConvoke && Policy.CastNext(convokeOnly: true) == GoldfishCastResult.Progress);
    }

    /// <summary>Clears turn-scoped permissions and effects and removes permanents scheduled to leave.</summary>
    internal void EndTurnState()
    {
        _tapCounterBonus = 0;
        if (_models.HasSpockModels && _inOwnTurn)
        {
            EndStargazerCombat();
        }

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

    /// <summary>Clears the pilot's remaining battlefield, hand, and library after elimination.</summary>
    internal void LeaveTable()
    {
        Board.Clear();
        Hand.Clear();
        _warpedExile?.Clear();
        _remaining = 0;
    }

    /// <summary>Discards the excess hand cards together and repeats if cleanup triggers draw more.</summary>
    internal void DiscardToHandSize()
    {
        if (_models.HasRalModels && RalUnlimitedHand())
        {
            return;
        }

        while (Hand.Count > PodRules.HandSize)
        {
            DiscardCards(Hand.Count - PodRules.HandSize);
        }
    }

    /// <summary>Moves cards from the top of the library to hand and queues the applicable draw events.</summary>
    internal void Draw(int count, bool opening = false, int lifeLoss = 0)
    {
        bool notifyOpponents = Driver is TableGame.Seat { Loss: null };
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
            if (_trackEndStepOpponentCounts)
            {
                TrackEndStepCounts();
                _endStepDraws += drawn;
            }

            Driver.CardsDrawn(drawn);
            DrawCardModels(drawn, notifyOpponents);
        }

        if (lifeLoss > 0)
        {
            Driver.ChangeLife(-(double)lifeLoss, checkForLoss: true);
        }

        ResolveTriggers();
    }

    /// <summary>Reveals the top card and applies the available land or free-cast route.</summary>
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

    /// <summary>Whether an active effect on this battlefield makes lands enter untapped.</summary>
    private bool LandsEnterUntapped => _hasUntappedLands && Board.Exists(source => source.Card.Effects.Any(effect =>
        effect.Kind == EffectKind.UntappedLands && source.IsActive(effect)));

    /// <summary>Puts a land on the battlefield with its entry tap state and fires landfall.</summary>
    internal void EnterLand(int id, bool forceTapped = false)
    {
        GoldfishCard card = Card(id);
        bool tapped = forceTapped || LandEntersTapped(card);
        if (tapped && LandsEnterUntapped)
        {
            tapped = false;
        }

        var land = new Permanent(card, id, Driver.Turn, true, tapped, 0, Driver.OwnTurns);
        Board.Add(land);
        if (_trackEndStepOpponentCounts)
        {
            TrackEndStepCounts();
            _endStepLandEntries++;
        }

        EnterCardModels(land);
        QueueAltarEntries(land);
        Fire(Trigger.Landfall);
    }

    /// <summary>Commits a cast from its permitted origin and resolves it if the table does not stop it.</summary>
    internal bool Cast(int id, bool free = false, TableRemoval.Target target = default, bool paidSweep = false,
        bool fromTop = false, Permanent? historicPermission = null, int walkingBallistaX = 1,
        ReadOnlySpan<int> unavailable = default)
    {
        if (Driver.Finished || !MayCast(id, fromTop || historicPermission is not null)
            || Driver.Life <= GoldfishCastForecast.ResolutionLifeLoss(this, id)
            || ((fromTop || historicPermission is not null) && id != TopCard)
            || (historicPermission is not null && HistoricTopSource(id) != historicPermission)
            || (free && target.Removal.Kind == TableRemoval.Kind.OpponentsBounce))
        {
            return false;
        }

        GoldfishCard spell = Card(id);
        GoldfishCard stackSpell = Mana.ApplyPaidSpellProtection(spell, free);
        int amount = 0;
        if (TableChosenSweep.IsVariable(spell))
        {
            if (free || target.Removal.Kind != TableRemoval.Kind.Sweep || target.Removal.ToughnessLimit is null
                || target.Caster != (Driver as TableGame.Seat))
            {
                target = TableChosenSweep.ChooseAfterPayment(this, id, Driver.Life);
            }

            if (target.Removal.ToughnessLimit is not int selectedAmount)
            {
                return false;
            }

            amount = selectedAmount;
        }
        else if (Driver is TableGame.Seat seat && TableChosenSweep.IsCrux(spell))
        {
            if (target.Caster != seat || target.Removal.Kind != TableRemoval.Kind.Sweep)
            {
                target = TableChosenSweep.Choose(seat, spell);
            }
            if (target.Caster is null)
            {
                return false;
            }
        }
        else if (!Driver.ChooseInteraction(spell, ref target, paidSweep))
        {
            return false;
        }

        bool flashback = FlashbackCost(id, spell) is not null;
        // Keep the forecast in scope while deferred cast triggers resolve on exit.
        using var castLife = RetainCastLifeLoss(id, target, fromTop: fromTop, walkingBallistaX: free ? 0 : walkingBallistaX);
        using var castScope = Driver.DeferCastTriggers();
        if (fromTop || historicPermission is not null)
        {
            TakeTopForPlay(historicPermission);
        }

        if (flashback)
        {
            TakeFromGraveyard(id);
        }
        bool removalMode = target.Controller is not null;
        TakeFromOrigin(id, amount, removalMode, unavailable: unavailable);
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

        if (Driver.Finished)
        {
            return false;
        }

        if (Driver.AnswerSpell(stackSpell, id < CommanderCount, target))
        {
            TableGame.FinishAnsweredSpell(this, id);
            if (flashback)
            {
                Hand.Remove(id);
                TakeFromGraveyard(id);
            }
            return false;
        }

        if (spell.Name == "Sickening Dreams")
        {
            Driver.DrainOpponents(false, amount, null);
            Driver.DamageSelf(amount);
        }
        if (amount > 0 && Driver is not TableGame.Seat)
        {
            Driver.ResolveSweep(spell);
        }
        else
        {
            target.Resolve();
        }
        ResolvePlacement(id, free: free, powerCounters: counters, removalMode: removalMode);
        if (flashback)
        {
            TakeFromGraveyard(id);
        }
        return true;
    }

    /// <summary>Removes the spell from its origin and records its cast before any response resolves.</summary>
    internal void TakeFromOrigin(int id, int sweepAmount = 0, bool removalMode = false,
        Cost? pendingCost = null, ReadOnlySpan<int> unavailable = default)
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

        bool instantOrSorcery = card.IsInstantOrSorcerySpell;
        if (instantOrSorcery && _inOwnTurn)
        {
            _ralInstantSorceryCasts++;
        }

        if (HasManaModels)
        {
            PayManaModelCost(id);
        }
        Driver.SpellCast();
        if (sweepAmount > 0)
        {
            PayChosenSweep(card, sweepAmount);
        }
        CastCardModels(id, removalMode, pendingCost, unavailable);
        if (_triggers is not null)
        {
            Trigger trigger = QueuedCastTrigger(card);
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

    /// <summary>Chooses the single cast event emitted when using the trigger queue.</summary>
    private static Trigger QueuedCastTrigger(GoldfishCard card) => card.IsCreature ? Trigger.CreatureCast
        : (card.Types & CardType.Spacecraft) != 0 ? Trigger.CreatureOrSpacecraftCast
        : card.IsInstantOrSorcerySpell ? Trigger.InstantOrSorceryCast : Trigger.NoncreatureCast;

    /// <summary>Evaluates an approximate effect from the current state and its random stream.</summary>
    internal int ResolveAmount(GoldfishApproximation approximation, Permanent? source) =>
        approximation.Resolve(ApproximationInput(approximation.Input, source), ApproximationRandom);

    /// <summary>Looks up an approximation input, including casts already budgeted in a forecast.</summary>
    private int ApproximationInput(GoldfishApproximationInput? input, Permanent? source, int additionalCasts = 0) =>
        input switch
        {
            GoldfishApproximationInput.TurnsInPlay => source is null ? 0 : Driver.OwnTurns - source.EnteredOnOwnerTurn,
            GoldfishApproximationInput.Artifacts => Board.Count(permanent => permanent.Card.Types.HasFlag(CardType.Artifact)),
            GoldfishApproximationInput.Creatures => Board.Count(permanent => permanent.Creature),
            GoldfishApproximationInput.Lands => Board.Count(permanent => permanent.Land),
            GoldfishApproximationInput.SpellsCastThisTurn => SpellsCastThisTurn + additionalCasts,
            GoldfishApproximationInput.LivingOpponents => Driver.LivingOpponents,
            _ => 0,
        };

    /// <summary>Resolves a spell, including battlefield entry and the applicable native effects.</summary>
    internal void Resolve(int id, bool entersTapped = false, bool free = false, int charge = 0, int powerCounters = 0) =>
        ResolvePlacement(id, entersTapped, free, charge, powerCounters);

    /// <summary>Places a resolving or directly deployed card and applies its supported entry state and effects.</summary>
    private Permanent? ResolvePlacement(int id, bool entersTapped = false, bool free = false, int charge = 0,
        int powerCounters = 0, bool indestructible = false, bool removalMode = false)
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
            RecordEndStepEntry(permanent);
            if (IsCommander(id))
            {
                CommanderInPlay[id] = true;
            }
        }

        if (permanent is not null)
        {
            EnterCardModels(permanent);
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

        Mana.Float(HasManaModels ? RitualOutput(card) : card.RitualMana);
        ApplyResolutionEffects(card, permanent, free, removalMode);
        if (card.HandExchangeDrawCount > 0)
        {
            ResolveHandExchange(card.HandExchangeDrawCount);
        }
        if (!_models.HasDoctorModels || !TryDoctorSearch(id, free))
        {
            Policy.Search.Resolve(card, charge: permanent?.Charge ?? 0, free: free);
        }
        if (permanent is not null)
        {
            FireSourceEvent(permanent, Trigger.EntersAndUpkeep);
            if (permanent.Charge > 0)
            {
                FireFirstCharge(permanent);
            }

            CommanderEnteredOrAttacked(permanent);
        }

        if (!TableChosenSweep.IsVariable(card))
        {
            Driver.ResolveSweep(card);
        }
        ResolveCardModels(id, permanent, free);
        return permanent;
    }

    /// <summary>Applies the original spell's chosen mode for both the original and its copies.</summary>
    private void ApplyResolutionEffects(GoldfishCard card, Permanent? source, bool free, bool removalMode)
    {
        switch (card.TableInteraction.Fallback)
        {
            case TableRemoval.Modal.None:
                GoldfishEffects.Apply(this, card, Trigger.Resolution, source, free: free);
                break;
            case TableRemoval.Modal.DrawTwo when !removalMode:
                Draw(2);
                break;
            case TableRemoval.Modal.GainFour when !removalMode:
                GainLife(4);
                break;
        }
    }

    /// <summary>Checks whether an effect applies as the permanent enters.</summary>
    internal bool FiresOnEntry(GoldfishCard card, Effect effect, ref int? entryCharge, bool isCommander) =>
        ((GoldfishEffects.Matches(effect.Trigger, Trigger.Resolution)
                && card.TableInteraction.Fallback == TableRemoval.Modal.None)
            || effect.Trigger == Trigger.EntersAndUpkeep
            || (isCommander && effect.Trigger == Trigger.CommanderEntersOrAttacks)
            || (effect.Trigger == Trigger.CreatureEnters && EntersAsCreature(card, ref entryCharge))
            || (effect.Trigger == Trigger.FirstCharge && card.Station is not null
                && (entryCharge ??= GoldfishStation.EntryCharge(this, card)) > 0))
        && ForecastEntryChargeMeetsMinimum(card, effect, ref entryCharge);

    /// <summary>Checks whether a card will enter as a creature at its starting charge.</summary>
    private bool EntersAsCreature(GoldfishCard card, ref int? entryCharge) =>
        card.IsCreature || (card.Station?.CreatureTier is not null
            && Permanent.IsCreatureAtCharge(card, entryCharge ??= GoldfishStation.EntryCharge(this, card)));

    /// <summary>Checks whether an effect's charge tier is active on entry.</summary>
    internal bool ForecastEntryChargeMeetsMinimum(GoldfishCard card, Effect effect, ref int? entryCharge) =>
        effect.MinimumCharge <= 0 || (card.Station is not null
            && (entryCharge ??= GoldfishStation.EntryCharge(this, card)) >= effect.MinimumCharge);

    /// <summary>Creates an attacking token copy and publishes or defers its token-entry events.</summary>
    internal Permanent CopyAttacking(Permanent original, bool deferTokenBatch = false)
    {
        GoldfishCard card = original.Card;
        var copy = new Permanent(card, -1, Driver.Turn, false, true, card.Power, Driver.OwnTurns) { LeavesAfterCombat = true };
        GoldfishStation.AddEntryCharge(this, copy);
        int extraFood = TookFoodReplacementCount;
        Board.Add(copy);
        RecordEndStepEntry(copy);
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

    /// <summary>Chooses and spends a supported protection card when responding to an interaction.</summary>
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
                && Mana.Pay(cost, tax, spend: false, effectLife: GoldfishCastForecast.LifeLoss(this, id, removalMode: needsRoll)))
            {
                best = id;
                bestPriority = priority;
            }
        }

        if (best < 0)
        {
            return false;
        }

        bool removalMode = (Card(best).Answers & allowed) == 0;
        if (removalMode && PolicyRandom.NextDouble() >= PodRules.ComboRemovalChance)
        {
            return false;
        }

        if (!Mana.Pay(CostToPay(best, out int answerTax), answerTax, effectLife: GoldfishCastForecast.LifeLoss(this, best, removalMode: removalMode)))
        {
            return false;
        }

        using var castLife = RetainCastLifeLoss(best, removalMode: removalMode);
        TakeFromOrigin(best, removalMode: removalMode);
        ResolvePlacement(best, removalMode: removalMode);
        return true;
    }

    /// <summary>Records a counter placed by this player, including counters placed on rival creatures.</summary>
    internal void RecordCreatureCounterPlacement(Permanent target, int amount)
    {
        if (_models.HasCreatureCounterEndStepEvents && amount != 0 && target.Creature)
        {
            _creatureCounterTurn = Driver.Turn;
        }
    }

    /// <summary>Adds one loyalty counter and records the placement if the permanent is a creature.</summary>
    private void AddLoyaltyCounter(Permanent permanent)
    {
        permanent.LoyaltyCounters++;
        RecordCreatureCounterPlacement(permanent, 1);
    }

    /// <summary>Records a planeswalker entry and initial loyalty counters on an entering creature.</summary>
    private void RecordEndStepEntry(Permanent permanent)
    {
        if (!_models.HasConditionedEndStepEntries)
        {
            return;
        }

        if (_models.HasPlaneswalkerEntryEndStepEvents && permanent.Card.IsPlaneswalker)
        {
            _planeswalkerEntryTurn = Driver.Turn;
        }

        RecordCreatureCounterPlacement(permanent, permanent.LoyaltyCounters);
    }

    /// <summary>Starts the current turn's tally on the first real draw or land entry for this seat.</summary>
    private void TrackEndStepCounts()
    {
        if (_endStepCountTurn != Driver.Turn)
        {
            _endStepCountTurn = Driver.Turn;
            _endStepDraws = 0;
            _endStepLandEntries = 0;
        }
    }

    /// <summary>Checks an intervening end-step condition against this turn or the current battlefield.</summary>
    internal bool MeetsEndStepCondition(EndStepRule rule) => rule switch
    {
        EndStepRule.CreatureCounterPlaced => _creatureCounterTurn == Driver.Turn,
        EndStepRule.PlaneswalkerEntered => _planeswalkerEntryTurn == Driver.Turn,
        EndStepRule.ThirtyCounters => Board.Where(permanent => !permanent.Removed && (permanent.Artifact || permanent.Creature))
            .Sum(permanent => Math.Abs((long)permanent.PowerCounters) + permanent.Charge
                + permanent.LoyaltyCounters + permanent.ForeshadowCounters) >= 30,
        _ => true,
    };

    /// <summary>Counts living table opponents that met the specified threshold this turn.</summary>
    internal int CountEndStepOpponents(EndStepRule rule) => LiveRivals().Count(rival =>
        rival.Player._endStepCountTurn == Driver.Turn
        && (rule == EndStepRule.OpponentDraws ? rival.Player._endStepDraws : rival.Player._endStepLandEntries) >= 2);

    /// <summary>Dispatches the active player's end step, including effects that watch rival turns.</summary>
    private void FireEndStep()
    {
        if (_endStepTableSeat is { } seat && !Driver.Finished)
        {
            QueueTrigger(Trigger.EndStep);
            QueueRivalTriggers(seat, Trigger.EndStep);
            ResolveTriggers();
        }
        else
        {
            Fire(Trigger.EndStep);
        }
    }

    /// <summary>Dispatches a trigger through the queue or directly for decks that need no queue.</summary>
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

    /// <summary>Chooses the modeled permanent that opposing removal should target.</summary>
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

    /// <summary>Removes a permanent and runs creature death events when the driver batches them.</summary>
    internal void Remove(Permanent permanent)
    {
        if (BatchDeaths && permanent.Creature)
        {
            RemoveCreatures([permanent]);
        }
        else
        {
            PutInGraveyard(permanent);
        }
    }

    /// <summary>Removes the battlefield object and updates commander presence and removal totals.</summary>
    internal void RemoveFromBoard(Permanent permanent)
    {
        if (_models.HasRalModels)
        {
            LeaveRal(permanent);
        }

        Board.Remove(permanent);
        permanent.Removed = true;
        if (IsCommander(permanent.Id))
        {
            CommanderInPlay[permanent.Id] = false;
            Driver.RecordCommanderRemoval();
        }
    }

    /// <summary>Removes a battlefield permanent and returns the eligible card to hand.</summary>
    internal void ReturnToHand(Permanent permanent)
    {
        RemoveFromBoard(permanent);
        // The table pilot chooses the command zone for its commanders. Tokens cease to exist.
        if (permanent.Id >= CommanderCount)
        {
            Hand.Add(permanent.Id);
        }
    }

    /// <summary>Removes all controlled creatures, batching their deaths when supported.</summary>
    internal int SweepCreatures()
    {
        if (BatchDeaths)
        {
            var creatures = Board.Where(permanent => permanent.Creature).ToArray();
            RemoveCreatures(creatures);
            return creatures.Length;
        }

        // A death can remove other creatures or return a new battlefield object.
        var snapshot = Board.Where(permanent => permanent.Creature).ToArray();
        int destroyed = 0;
        for (int i = snapshot.Length - 1; i >= 0; i--)
        {
            if (!snapshot[i].Removed)
            {
                Remove(snapshot[i]);
                destroyed++;
            }
        }

        return destroyed;
    }

    internal ReadOnlySpan<int> Library => _library.AsSpan(0, _remaining);
    internal int MulliganBottomCount { get; private set; }

    /// <summary>Swaps two positions in the remaining library.</summary>
    internal void SwapLibraryCards(int first, int second) =>
        (_library[first], _library[second]) = (_library[second], _library[first]);

    /// <summary>Removes a selected library slot and records that the pilot accessed it.</summary>
    internal void SetAside(int index)
    {
        RecordSlotAccess(_library[index]);
        Array.Copy(_library, index + 1, _library, index, --_remaining - index);
    }

    /// <summary>Checks for a live ability that permits an ordinary land play from the top.</summary>
    internal bool CanPlayLandFromTop() => _hasLandsFromTop && Board.Any(permanent =>
        !permanent.Land && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.LandsFromTop
            && permanent.IsActive(effect)));

    /// <summary>Finds an unused permanent that grants permission to play the historic top card.</summary>
    internal Permanent? HistoricTopSource(int id)
    {
        if (!_hasHistoricFromTop || id < 0 || id != TopCard || !Card(id).IsHistoric)
        {
            return null;
        }

        return Board.Find(permanent => permanent.LastHistoricPlayTurn != Driver.Turn
            && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.HistoricFromTop && permanent.IsActive(effect)));
    }

    /// <summary>Consumes the top-card permission, plays the land, and grants Food for historic play.</summary>
    internal void PlayLandFromTop(int id, Permanent? historicPermission)
    {
        TakeTopForPlay(historicPermission);
        EnterLand(id);
        if (historicPermission is not null)
        {
            MakeTokens(GoldfishTokenType.Food, 1);
        }
    }

    /// <summary>Removes the top card and records use of its historic play permission.</summary>
    private void TakeTopForPlay(Permanent? historicPermission)
    {
        RemoveTop();
        if (historicPermission is not null)
        {
            historicPermission.LastHistoricPlayTurn = Driver.Turn;
        }
    }

    internal int TopCard => _remaining == 0 ? -1 : _library[_remaining - 1];

    /// <summary>Records access to the top slot and removes it from the remaining library.</summary>
    internal void RemoveTop()
    {
        RecordSlotAccess(TopCard);
        _remaining--;
    }

    internal GoldfishStatistics? SlotAccess { get; init; }

    internal int? MillComboSource { get; private set; }

    /// <summary>Removes up to the requested number of library cards without a draw or discard.</summary>
    internal void MillFromTop(int count, int? comboSource = null)
    {
        if (_remaining > 0 && _remaining <= count)
        {
            MillComboSource = comboSource;
        }

        int remaining = Math.Max(0, _remaining - count);
        if (HasManaModels || _models.HasLandModels || _tracksDescend || _models.HasDoctorModels || _models.HasRalModels || _models.HasSpockModels || _models.HasCounselModels)
        {
            for (int i = _remaining - 1; i >= remaining; i--)
            {
                RecordGraveyardCard(_library[i], endOfBatch: i == remaining);
            }
        }

        _remaining = remaining;
    }

    /// <summary>Records when a paired simulation first accessed the given deck slot.</summary>
    internal void RecordSlotAccess(int id) => SlotAccess?.RecordSlotAccess(id, Driver.Turn);

    /// <summary>Appends a card to the top of the remaining library.</summary>
    internal void PutOnTop(int id)
    {
        MillComboSource = null;
        _library[_remaining++] = id;
    }

    /// <summary>Shuffles the remaining library and notifies living rivals if the shuffle ends a search.</summary>
    internal void Shuffle(bool searchedLibrary)
    {
        if (_script?.KeepDeckOrder != true)
        {
            _shuffle.Shuffle(_library.AsSpan(0, _remaining));
        }

        if (!searchedLibrary || Driver is not TableGame.Seat seat || !seat.Game.HasOpponentSearchEvents || Driver.Finished)
        {
            return;
        }

        foreach (TableGame.Seat rival in seat.Game.Seats)
        {
            if (rival != seat && rival.Player._models.HasOpponentSearchEvents)
            {
                _triggers!.ResolveOpponentEvent(rival.Player, Trigger.OpponentSearches, seat.Position);
            }
        }
    }
}
