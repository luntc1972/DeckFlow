using System.Runtime.InteropServices;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Maintains one pilot's library, hand, battlefield, and turn state.</summary>
internal sealed partial class GoldfishPlayer
{
    /// <summary>Represents one battlefield object, with its card slot, current face, and counters.</summary>
    internal sealed partial class Permanent(GoldfishCard card, int id, int turn, bool land, bool tapped, int power, int? ownerTurns = null)
    {
        private readonly GoldfishCard _frontFace = card;
        private GoldfishCard? _transformedFace;
        private GoldfishCard? _animatedFace;
        private int? _startingToughness = card.Toughness;

        internal GoldfishCreatureGrant? AttackGrant => _frontFace.AttackTransform?.Grant;
        internal bool TransformedOnAttack => _transformedFace is not null && _frontFace.AttackTransform is not null;
        internal GoldfishCard Card => _animatedFace ?? _transformedFace ?? _frontFace;
        internal int Id { get; } = id;
        internal int Entered { get; } = turn;
        internal int EnteredOnOwnerTurn { get; } = ownerTurns ?? turn;
        internal bool EchoPaid { get; set; }
        internal bool OffspringPaid { get; init; }
        internal bool Land { get; } = land;
        internal bool Tapped { get; set; } = tapped;
        internal int FirstTapTurn { get; set; } = -1;
        internal int Charge
        {
            get;
            set
            {
                field = value;
                CheckAttachments();
            }
        }
        /// <summary>Checks whether a permanent has reached an effect's required charge tier.</summary>
        internal int LastPowerManaTurn { get; set; } = -1;
        internal bool IsActive(Effect effect) => Charge >= effect.MinimumCharge && (!effect.RequiresHarness || Harnessed);
        internal bool Harnessed { get; set; }
        internal bool Removed
        {
            get;
            set
            {
                field = value;
                if (value)
                {
                    DetachEquipment();
                }
            }
        }
        internal bool Creature => _animatedFace is not null || AnimatedBasePower.HasValue || AnimatedByCounterEquipment
            || (!Land && (LeavesAfterCombat || IsCreatureAtCharge(Card, Charge)));
        internal bool Artifact => (Card.Types & CardType.Artifact) != 0;
        internal int? AnimatedBasePower
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    CheckAttachments();
                }
            }
        }
        internal GoldfishTokenType? ResourceToken { get; init; }
        /// <summary>Determines whether a printed or stationed permanent is a creature at the given charge.</summary>
        internal static bool IsCreatureAtCharge(GoldfishCard card, int charge) =>
            card.IsCreature || (card.Station?.CreatureTier is int tier && charge >= tier);
        internal GoldfishPlayer? ScalingController { get; init; }
        internal long CounterCount => Math.Abs((long)PowerCounters) + Math.Max(0, ForeshadowCounters) + Math.Max(0, TimeCounters)
            + Math.Max(0, Charge) + Math.Max(0, LoyaltyCounters) + Math.Max(0, LoreCounters);
        private int ScalingBonus => (ScalingController is { } owner && Card.ScalingToken is { } kind
            ? owner.ScalingTokenBonus(kind)
            : 0) + CounterEquipmentBonus;
        private int _power = power;
        private readonly int _startingPower = power;
        // SetFace already adjusts _power by the difference in printed power. Animation
        // replaces that base while retaining counters and other permanent adjustments.
        private int AnimationBonus => _animatedFace is null ? 0
            : _animatedFace.Power - _startingPower - ((_transformedFace ?? _frontFace).Power - _frontFace.Power);
        internal int Power
        {
            get => _power + ScalingBonus + AnimationBonus - AuraPenalty;
            set => _power = value - ScalingBonus - AnimationBonus + AuraPenalty;
        }
        internal int PowerCounters { get; set; }
        internal int ForeshadowCounters { get; set; }
        internal int TimeCounters { get; set; }
        internal int LoyaltyCounters { get; set; } = card.StartingLoyalty ?? 0;
        internal int LastChargeTurn { get; set; } = -1;
        internal int LastHistoricCastTurn { get; set; } = -1;
        private Dictionary<Effect, (int Turn, int Count)>? _resolutionCounts;

        internal int ResolutionCount(Effect effect, int turn) =>
            _resolutionCounts is not null && _resolutionCounts.TryGetValue(effect, out var previous) && previous.Turn == turn
                ? previous.Count : 0;

        internal int NextResolution(Effect effect, int turn)
        {
            int index = ResolutionCount(effect, turn);
            _resolutionCounts ??= new(ReferenceEqualityComparer.Instance);
            _resolutionCounts[effect] = (turn, index + 1);
            return index;
        }
        internal bool TemporaryUnblockable { get; set; }
        internal int LastHistoricPlayTurn { get; set; } = -1;
        internal int LastGraveyardCastTurn { get; set; } = -1;
        internal int TemporaryPower { get; set; }
        internal int? BaseToughness
        {
            get => _animatedFace?.Toughness ?? _transformedFace?.Toughness ?? _startingToughness;
            init => _startingToughness = value;
        }
        internal int StartingPower => _animatedFace?.Power ?? _startingPower;
        internal int LegacyDamage { get; set; }
        internal int TemporaryToughness { get; set; }
        internal bool TemporaryHexproof { get; set; }
        internal bool TemporaryIndestructible { get; set; }
        internal bool TemporaryTrample { get; set; }
        internal bool TemporaryDoubleStrike { get; set; }
        internal bool TemporaryHaste { get; set; }

        internal bool HasTrample => TemporaryTrample || (Card.TrampleCharge is int charge && Charge >= charge);

        /// <summary>Changes the displayed face and adjusts power by the difference in printed power.</summary>
        internal bool RemainsTransformed { get; private set; }

        internal void SetFace(GoldfishCard? face, bool permanent = false)
        {
            RemainsTransformed = permanent;
            if (_transformedFace != face)
            {
                Power += (face ?? _frontFace).Power - (_transformedFace ?? _frontFace).Power;
                _transformedFace = face;
                CheckAttachments();
            }
        }

        // The underlying land and its abilities survive this temporary change of characteristics.
        internal void AnimateLand(GoldfishLandAnimation animation, int basePower, int baseToughness)
        {
            GoldfishCard land = _transformedFace ?? _frontFace;
            _animatedFace = land with
            {
                IsCreature = true,
                Types = land.Types | CardType.Creature | (animation.Artifact ? CardType.Artifact : default),
                Power = basePower,
                Toughness = baseToughness,
                HasFlying = land.HasFlying || animation.Flying,
                IsEvasive = land.IsEvasive || animation.Flying,
                AllCreatureTypes = land.AllCreatureTypes || animation.AllCreatureTypes,
                CreatureSubtypes = [.. land.CreatureSubtypes, .. animation.Subtypes],
                Subtypes = [.. land.Subtypes, .. animation.Subtypes],
                Effects = animation.Infect
                    ? [.. land.Effects, new Effect(EffectKind.Infect, Trigger.Continuous, 1)]
                    : land.Effects,
            };
            AnimatedBasePower = null;
            CheckAttachments();
        }

        internal void ClearTemporaryGrants()
        {
            TemporaryHexproof = false;
            TemporaryIndestructible = false;
            ReturnTappedTurn = -1;
            ReturnTappedCount = 0;
        }

        internal void ClearTemporaryEffects()
        {
            TemporaryPower = 0;
            TemporaryToughness = 0;
            LegacyDamage = 0;
            ClearTemporaryGrants();
            TemporaryTrample = false;
            TemporaryDoubleStrike = false;
            TemporaryHaste = false;
            TemporaryUnblockable = false;
            AnimatedBasePower = null;
            if (_animatedFace is not null)
            {
                _animatedFace = null;
                CheckAttachments();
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
    private readonly bool _hasUntappedLands;
    private readonly bool _hasCommanderEvents;
    private readonly bool _hasFirstChargeEvents;
    private readonly List<int>? _playableExile;
    private HashSet<int>? _freeExile;
    internal bool PlaysFreeFromExile(int id) => _freeExile?.Contains(id) == true;
    private List<int>? _warpedExile;
    private readonly int[] _casts;
    private readonly Random _shuffle;
    private readonly GoldfishScript? _script;
    private int _remaining;
    private int _lastTurn;
    internal int SpellsCastThisTurn { get; private set; }
    private int _instantSorceryCastsThisTurn;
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
        _approximationSeed = approximationSeed;
        _health = health;
        _playLeftovers = playLeftovers;
        GoldfishDeckFacts facts = deck.Facts;
        _models = facts;
        HasCounterDamage = facts.HasCounterDamage;
        _hasTokenEvents = facts.HasTokenEvents;
        _tracksDescend = facts.TracksDescend;
        _hasDiscardEvents = facts.HasDiscardEvents;
        HasDiscardMana = facts.HasDiscardMana;
        _trackArtifactTokens = facts.TracksArtifactTokens;
        _hasAnyTokenEvents = facts.HasAnyTokenEvents;
        _hasHistoricCastEvents = facts.HasHistoricCastEvents;
        _hasOtherPermanentEntryEvents = facts.HasOtherPermanentEntryEvents;
        HasTokenTapMana = facts.HasTokenTapMana;
        _hasFirstTapUntap = facts.HasFirstTapUntap;
        HasCounterRules = facts.HasCounterRules;
        _hasCostReducers = facts.HasCostReducers;
        HasOpponentCastEvents = facts.HasOpponentCastEvents;
        HasOpponentDrawEvents = facts.HasOpponentDrawEvents;
        _hasLegendaryCastEvents = facts.HasLegendaryCastEvents;
        HasTokenBatchEvents = facts.HasTokenBatchEvents;
        _hasNontokenCreatureEntryEvents = facts.HasNontokenCreatureEntryEvents;
        _cards = facts.Cards;
        _hasCommanderEvents = facts.HasCommanderEvents;
        _hasFirstChargeEvents = facts.HasFirstChargeEvents;
        if (facts.HasPlayableExile || facts.HasCopyOrLoyaltyEvents)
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
        HasArtifactTapMana = facts.HasArtifactTapMana;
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
        Mana = new GoldfishMana(this, facts.HasArtifactManaGroups);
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

    private bool _hexproofUntilEndOfTurn;
    internal bool HasPlayerHexproof => _hexproofUntilEndOfTurn
        || Board.Exists(piece => !piece.Removed && piece.Card.PlayerHexproof == PlayerHexproofDuration.WhileControlled);

    private void ResolvePlayerHexproof(GoldfishCard card)
    {
        if (card.PlayerHexproof == PlayerHexproofDuration.UntilEndOfTurn)
        {
            _hexproofUntilEndOfTurn = true;
        }
    }

    internal bool HasCounterDamage { get; }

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
        !CannotCastSpells && (!HasManaModels || CanCastManaModel(id)) && TrySelectSpellTarget(Card(id), out _)
        && TrySelectPlayerTarget(Card(id), id, out _)
        && (Card(id).Reanimation is null || Graveyard.Any(i => Card(i).IsCreature))
        && (!Driver.ChecksCastingRestrictions || Driver.MayCastSpell(Card(id), !fromTop && Hand.Contains(id)));

    /// <summary>Checks the mana payoff or ordered combo pieces before spending any resources.</summary>
    internal bool MayCastSequence(ReadOnlySpan<int> pending, int excluded = -1,
        GoldfishCastingRestrictions.Projection earlier = default)
    {
        if (CannotCastSpells && (excluded >= 0 || !pending.IsEmpty))
        {
            return false;
        }
        if (!Driver.ChecksCastingRestrictions)
        {
            return true;
        }

        if (excluded >= 0)
        {
            return Driver.MayCastSpell(Card(excluded), Hand.Contains(excluded), earlier);
        }
        for (int i = 0; i < pending.Length; i++)
        {
            int id = pending[i];
            var spell = Card(id);
            if (!Driver.MayCastSpell(spell, Hand.Contains(id), earlier, pending[..i]))
            {
                return false;
            }
            earlier = earlier.After(spell);
        }
        return true;
    }

    /// <summary>Resolves alternative costs, the chosen X, commander tax, and eligible reductions.</summary>
    internal Cost CostToPay(int id, out int tax, out bool discounted, int counterX = 1, Cost? alternativeCost = null,
        Cost? additionalCost = null)
    {
        discounted = false;
        GoldfishCard card = Card(id);
        Cost cost = alternativeCost ?? card.CastingCost;
        if (HasRestrictedMana && card.IsInstantOrSorcerySpell)
        {
            cost = cost with { InstantOrSorcerySpell = true };
        }
        if (_models.HasCounterTransform && !card.IsCreature && !card.IsLand)
        {
            cost = cost with { NoncreatureSpellSlot = id + 1 };
        }
        if (card.IsLegendary)
        {
            cost = cost with { LegendarySpell = true };
        }
        if (alternativeCost is null && Driver is TableGame.Seat && TableGame.IsCounterDamageSource(card))
        {
            cost = cost with { HasX = false, Generic = card.CounterDamage!.ManaPerX * counterX };
            discounted = true;
        }

        tax = Tax(id);
        if (!MayCast(id))
        {
            return cost with { IsPayable = false };
        }

        if (alternativeCost is null && (CastsFreeWithCommander(card) || PlaysFreeFromExile(id)))
        {
            discounted = true;
            // Casting without the printed cost can still require additional costs or a tax.
            cost = cost.InstantOrSorcerySpell ? FreeCost with { InstantOrSorcerySpell = true } : FreeCost;
            if (additionalCost is null)
            {
                return cost;
            }
        }

        if (additionalCost is not null)
        {
            cost = cost with
            {
                Generic = cost.Generic + additionalCost.Generic,
                Symbols = [.. cost.Symbols, .. additionalCost.Symbols],
                Life = cost.Life + additionalCost.Life,
                IsPayable = cost.IsPayable && additionalCost.IsPayable,
            };
        }

        if (_temporarySpellDiscount > 0 && cost.Generic > 0 && card.IsInstantOrSorcerySpell)
        {
            cost = cost with { Generic = Math.Max(0, cost.Generic - _temporarySpellDiscount) };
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
        GoldfishSpellFilter.White => (card.PermanentColors & ManaColor.White) != 0,
        GoldfishSpellFilter.Blue => (card.PermanentColors & ManaColor.Blue) != 0,
        GoldfishSpellFilter.Black => (card.PermanentColors & ManaColor.Black) != 0,
        GoldfishSpellFilter.Red => (card.PermanentColors & ManaColor.Red) != 0,
        GoldfishSpellFilter.Green => (card.PermanentColors & ManaColor.Green) != 0,
        _ => false,
    };

    internal bool HasCombatKeywords { get; }
    internal bool HasCreatureTapActivations { get; }
    internal bool HasTokenTapMana { get; }
    internal bool HasCounterRules { get; }
    internal bool HasCycling { get; }
    private bool HasFreeWithCommander { get; }
    private bool HasWarp { get; }
    internal IReadOnlyList<int> WarpedExile => _warpedExile is null ? Array.Empty<int>() : _warpedExile;
    internal bool HasConvoke { get; }
    internal bool HasLegendaryCreatureMana { get; }

    internal bool HasRestrictedMana => _models.HasRestrictedMana;
    internal bool HasArtifactTapMana { get; }
    internal bool AfterCombat { get; private set; }

    internal GoldfishUntapLoop? UntapLoop(GoldfishCard card) => _models.CardRules.UntapLoop(card);

    /// <summary>Checks whether the permanent can act through summoning sickness.</summary>
    internal bool Ready(Permanent permanent) => !permanent.Creature || ReadyAsCreature(permanent);

    // Defender affects declaration only. Tap abilities and entering already attacking remain legal.
    internal bool CanDeclareAttacker(Permanent creature) =>
        creature.Creature && !creature.Removed && !creature.Tapped && !creature.Card.HasDefender && Ready(creature);

    private bool ReadyAsCreature(Permanent permanent) =>
        permanent.Card.HasHaste || permanent.TemporaryHaste || permanent.HasProtectiveEquipment || permanent.Entered < _lastTurn;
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
        PhaseIn();
        _tapCounterBonus = 0;
        _inOwnTurn = true;
        Policy.StartTurn();
        AfterCombat = false;
        _lastTurn = Driver.Turn;
        _temporarySpellDiscount = 0;
        foreach (Permanent permanent in Board)
        {
            if (!permanent.Card.SkipsNormalUntap)
            {
                permanent.Tapped = false;
            }
            if (permanent.TransformedOnAttack && !permanent.RemainsTransformed)
            {
                TriggerTransformation(permanent, GoldfishStackPilot.ModelAbility.UpkeepTransform);
            }
            else if (!permanent.RemainsTransformed)
            {
                permanent.SetFace(null);
            }
        }

        Fire(Trigger.TurnStart);
    }

    // Beginning-of-draw-step triggers wait until after the turn-based draw.
    private void DrawForTurn()
    {
        using var deferred = _models.HasDrawStepEvents ? _triggers!.DeferUntilRuleCompletes() : default;
        if (_models.HasDrawStepEvents)
        {
            QueueTrigger(Trigger.DrawStep);
        }
        var pending = CaptureRivalReactions(GoldfishRuleEvent.OpponentDrawStep);
        Draw(1);
        pending?.Resolve();
    }

    /// <summary>Runs draw, precombat and postcombat main phases, combat, and end-step effects.</summary>
    internal void PlayOwnTurn()
    {
        bool handChangedInCombat = false;
        Driver.SetMainPhase(false);
        var stack = (Driver as TableGame.Seat)?.Game.StackPilot;
        if (stack is null)
        {
            DrawForTurn();
        }
        else
        {
            stack.AdvanceTurnAction(DrawForTurn);
            if (Driver.Finished)
            {
                return;
            }
        }
        Driver.SetMainPhase(true);
        BeginFirstMain();
        if (Driver.Finished)
        {
            return;
        }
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
            // Play the exiled card at a main-phase decision after the ability has resolved.
            // A new permanent can still participate in stationing and combat this turn.
            while (_freeExile is { Count: > 0 } && !Driver.Finished && Policy.CastNext(exileOnly: true) == GoldfishCastResult.Progress)
            {
                PlayAdditionalLands(ref landPlays);
            }
        }

        if (!Driver.Finished)
        {
            bool stationed = GoldfishStation.Play(this, beforeCombat: true);
            PlayAdditionalLands(ref landPlays);
            UseTokenForEvasion();
            if (stack is not null)
            {
                FinishStackMainPhase(stack, ref landPlays, stationed);
            }
            Driver.SetMainPhase(false);
            if (stack is not null && Driver.Finished)
            {
                return;
            }
            if (stack is null)
            {
                GoldfishCombat.Attack(this);
            }
            else
            {
                if (stack.UseCardModels)
                {
                    // A draw followed by a discard can change the available spells without changing hand size.
                    Span<int> before = Hand.Count <= 128 ? stackalloc int[Hand.Count] : new int[Hand.Count];
                    CollectionsMarshal.AsSpan(Hand).CopyTo(before);
                    stack.AdvanceTurnAction(() => GoldfishCombat.Attack(this), GoldfishStackPilot.TurnStep.EndOfCombat);
                    handChangedInCombat = !before.SequenceEqual(CollectionsMarshal.AsSpan(Hand));
                }
                else
                {
                    stack.AdvanceTurnAction(() => GoldfishCombat.Attack(this), GoldfishStackPilot.TurnStep.EndOfCombat);
                }
            }
            Driver.SetMainPhase(true);
        }

        if (!Driver.Finished)
        {
            bool stationed = GoldfishStation.Play(this, beforeCombat: false);
            AfterCombat = true;
            Policy.ActivateCreatureTaps();
            if (handChangedInCombat)
            {
                // Combat can put a land or a spell in hand even when nobody responds or stations.
                ReconsiderMainPhasePlays(ref landPlays);
            }
            else
            {
                while (!Driver.Finished && CastAfterCombat())
                {
                    PlayAdditionalLands(ref landPlays);
                }
                PlayAdditionalLands(ref landPlays);
            }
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
            if (HasCounterDamage && Driver is TableGame.Seat seat)
            {
                seat.GrowCounterDamage();
            }
            ActivatePostcombatLands();

            if (stack is not null)
            {
                FinishStackMainPhase(stack, ref landPlays, stationed);
            }
            Driver.SetMainPhase(false);
            if (stack is not null && Driver.Finished)
            {
                return;
            }
            if (warped is { Removed: false } && Board.Contains(warped))
            {
                RemoveFromBoard(warped);
                (_warpedExile ??= []).Add(warped.Id);
            }

            if (stack is null)
            {
                StartEndStep();
            }
            else
            {
                stack.AdvanceTurnAction(StartEndStep, GoldfishStackPilot.TurnStep.EndStep);
            }
        }
    }

    // A response can draw a land, return a spell to hand or make new crew available.
    // Both main phases share the same land allowance, including every reopened decision.
    private void ReconsiderMainPhasePlays(ref int landPlays)
    {
        do
        {
            if (!Driver.Finished && landPlays == 0 && Policy.PlayLand())
            {
                landPlays++;
            }
            PlayAdditionalLands(ref landPlays);
        }
        while (!Driver.Finished && Policy.CastNext() == GoldfishCastResult.Progress);
    }

    private void FinishStackMainPhase(GoldfishStackPilot stack, ref int landPlays, bool stationed)
    {
        // A response to station can put a castable crew member back in hand. Reconsider it before passing.
        while (!Driver.Finished && (stationed || stack.PassMainPhase(AfterCombat)))
        {
            ReconsiderMainPhasePlays(ref landPlays);

            if (Driver.Finished)
            {
                return;
            }
            if (AfterCombat)
            {
                Policy.ActivateCreatureTaps();
                ActivatePostcombatLands();
            }
            else
            {
                Policy.Activate();
            }
            stationed = !Driver.Finished && GoldfishStation.Play(this, beforeCombat: !AfterCombat);
        }
    }

    private void StartEndStep()
    {
        if (Driver is TableGame.Seat seat && seat.Game.HasEachEndStep)
        {
            seat.Game.FireEndStep(seat);
        }
        else
        {
            Fire(Trigger.EndStep);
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
        ExpireTurnEffects();
        FinishOwnTurn();
    }

    // Static abilities that apply during your turn remain active through cleanup priority.
    internal void FinishOwnTurn() => _inOwnTurn = false;

    internal void ExpireTurnEffects()
    {
        ExpirePlayerEffects();
        _landSacrificeGrants?.Clear();
        _tapCounterBonus = 0;
        // Phasing out keeps the object, but effects lasting until end of turn still expire.
        if (_phased is not null)
        {
            foreach (var permanent in _phased)
            {
                permanent.ClearTemporaryEffects();
            }
        }

        ClearTemporaryExile(_inOwnTurn);
        _milledCards?.Clear();
        _freeExile?.Clear();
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
                permanent.ClearTemporaryEffects();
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

    private bool _discardingToHandSize;

    /// <summary>Keep the active player's cleanup choices in scope through discard triggers and priority.</summary>
    internal void DiscardToHandSize()
    {
        _discardingToHandSize = true;
        try
        {
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot } seat)
            {
                pilot.Cleanup(seat);
            }
            else
            {
                DiscardExcessCards();
            }
        }
        finally
        {
            _discardingToHandSize = false;
        }
    }

    /// <summary>Discard excess cards together. The stack handles its own repeat cleanup steps.</summary>
    internal void DiscardExcessCards()
    {
        if (_models.HasHandGrant && Board.Exists(p => !p.Removed && !p.Land
            && p.Card.Effects.Any(e => e.Kind == EffectKind.NoMaximumHandSize && p.IsActive(e))))
        {
            return;
        }

        while (Hand.Count > PodRules.HandSize)
        {
            DiscardCards(Hand.Count - PodRules.HandSize);
        }
    }

    private HashSet<int>? _drawnIntoHand;

    internal void PutIntoHand(int id)
    {
        // A returned or searched card is a new object, even if this slot was drawn earlier.
        _drawnIntoHand?.Remove(id);
        Hand.Add(id);
    }

    private void DrawIntoHand(bool opening = false)
    {
        int id = _library[--_remaining];
        RecordSlotAccess(id);
        Hand.Add(id);
        if (!opening && _models.HasDrawStepEvents)
        {
            (_drawnIntoHand ??= []).Add(id);
        }
    }

    internal bool WonByLibraryDraw { get; private set; }

    /// <summary>Moves cards from the top of the library to hand and queues the applicable draw events.</summary>
    internal void Draw(int count, bool opening = false, int lifeLoss = 0, bool winIfEmpty = false)
    {
        // A seat can leave during a draw batch. Opponents still observe cards drawn before that loss.
        if (Driver is TableGame.Seat { Loss: not null })
        {
            return;
        }

        if (winIfEmpty && _remaining <= count)
        {
            // This instruction wins before queued draw triggers or state-based losses can resolve.
            while (_remaining > 0)
            {
                DrawIntoHand();
                _health?.SeeCard();
            }
            if (lifeLoss > 0)
            {
                if (Driver is TableGame.Seat seat)
                {
                    seat.LoseLifeDuringWinningAbility(lifeLoss);
                }
                else
                {
                    Driver.ChangeLife(-lifeLoss, checkForLoss: false);
                }
            }
            WonByLibraryDraw = true;
            Driver.WinByCombo();
            return;
        }

        int drawn = DrawBatch(count, opening);
        if (drawn > 0)
        {
            DrawCardModels(drawn, CaptureDrawModels(drawn));
        }

        if (lifeLoss > 0)
        {
            Driver.ChangeLife(-(double)lifeLoss, checkForLoss: true);
        }

        ResolveTriggers();
    }

    /// <summary>Move cards and queue draw events before resolving any direct draw reactions.</summary>
    internal int DrawBatch(int count, bool opening)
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

            DrawIntoHand(opening);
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
        return drawn;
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
            if (allowFreeCast && Policy.WantsFreeCast(id, card, out int? selectedX) && card.ManaValue <= Policy.DistinctLandNames())
            {
                Cast(id, free: true, fromTop: true, selectedX: selectedX);
            }

            if (_remaining > 0 && _library[_remaining - 1] == id)
            {
                Draw(1);
            }
        }
    }

    private bool LandsEnterUntapped => _hasUntappedLands && Board.Exists(source => !source.Removed && source.Card.Effects.Any(effect =>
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
        _landsEnteredThisTurn++;
        int entryCount = EntryTriggerCount(land);
        EnterCardModels(land);
        QueuePermanentEntries(land);
        Fire(Trigger.Landfall, entryCount);
        OfferLandFetch(land);
    }

    /// <summary>Commits a cast from its permitted origin and resolves it if the table does not stop it.</summary>
    internal bool Cast(int id, bool free = false, TableRemoval.Target target = default, bool paidSweep = false,
        bool fromTop = false, Permanent? historicPermission = null, int counterX = 1,
        GraveyardCastCost? graveyardCost = null, Permanent? modeTarget = null, int? selectedX = null, Permanent? ritualVictim = null,
        Cost? searchReserve = null, bool? offspringPaid = null)
    {
        free |= PlaysFreeFromExile(id);
        if (Driver.Finished || !MayCast(id, fromTop || historicPermission is not null) || Driver.Life <= GoldfishPolicy.LifeLoss(this, id)
            || (graveyardCost is not null && (free || !MayUseGraveyardPermission(id, graveyardCost, counterX)))
            || ((fromTop || historicPermission is not null) && id != TopCard)
            || (historicPermission is not null && HistoricTopSource(id) != historicPermission)
            || (free && target.Removal.Kind == TableRemoval.Kind.OpponentsBounce))
        {
            return false;
        }

        GoldfishCard spell = Card(id);
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: false } pilot } seat)
        {
            if (!free || fromTop || historicPermission is not null || paidSweep || target != default)
            {
                throw new NotSupportedException("The scripted root must be a free permanent cast from hand.");
            }
            return pilot.Cast(seat, id);
        }

        if (!Driver.ChooseInteraction(spell, ref target, paidSweep) || !TrySelectPlayerTarget(spell, id, out int? playerTarget))
        {
            return false;
        }

        if (spell.SpellMode is not null && !target.IsModal && (target != default || (modeTarget is null
            ? !TrySelectSpellTarget(spell, out modeTarget) : !LegalSpellChoice(spell, modeTarget))))
        {
            return false;
        }
        GraveyardTarget? reanimation = null;
        if (!PrepareReanimation(spell, ref reanimation))
        {
            return false;
        }
        // Flashback is an alternative cost, never a free cast. Recheck the live cost
        // only after verifying the identity of the spell in the graveyard.
        if (graveyardCost?.ReturnCreature is { } creature && !PayByReturningCreature(id, creature))
        {
            return false;
        }
        if (graveyardCost is { Flashback: true } permission)
        {
            Cost alternative = CostToPay(id, out int extra, out _, alternativeCost: spell.FlashbackCost);
            if (!Mana.PayForSpell(spell, modeTarget, alternative, extra, reserve: permission.Reserve,
                effectLife: GoldfishPolicy.LifeLoss(this, id), convoke: spell.HasConvoke, persistentReserve: permission.PersistentReserve))
            {
                return false;
            }
        }
        // The standard cast policy already paid for a spell selected via a temporary play permission.
        if (graveyardCost is { Source: not null } cost
            && !Mana.Pay(CostToPay(id, out int tax, out _, counterX), tax, effectLife: GoldfishPolicy.LifeLoss(this, id), sacrifice: cost.Land))
        {
            return false;
        }
        // Free casts can still pay additional costs. Normal policy casts already chose a combined cost.
        if (spell.OffspringCost is { } offspringCost && (offspringPaid == true
            || (offspringPaid is null && free
                && Mana.Pay(CostToPay(id, out int extraTax, out _, alternativeCost: offspringCost), extraTax,
                    effectLife: GoldfishPolicy.LifeLoss(this, id), convoke: spell.HasConvoke))))
        {
            spell = spell with { OffspringPaid = true };
        }
        GoldfishCard stackSpell = Mana.ApplyPaidSpellProtection(spell, free);
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } models } caster)
        {
            int powerCounters = !free && TableGame.IsCounterDamageSource(spell) ? counterX : 0;
            return models.CastModel(caster, id, stackSpell, free, target, powerCounters,
                fromTop || historicPermission is not null, historicPermission, remaining: searchReserve,
                graveyardCost: graveyardCost, modeTarget: modeTarget,
                reanimation: reanimation, selectedX: selectedX, ritualVictim: ritualVictim);
        }

        stackSpell = AnnounceCast(stackSpell, free, searchReserve);
        int charge = SunburstCharge(spell, free);
        if (_triggers?.Solo is { } solo)
        {
            return solo.Cast(new(id, stackSpell, free, charge, target, modeTarget, reanimation, playerTarget),
                fromTop || historicPermission is not null, historicPermission, searchReserve, graveyardCost, selectedX, ritualVictim);
        }
        using var castScope = Driver.DeferCastTriggers();
        if (fromTop || historicPermission is not null)
        {
            TakeTopForPlay(historicPermission);
        }

        int sweepX = TakeFromOrigin(id, searchReserve, graveyardCost: graveyardCost, modeTarget: modeTarget,
            reanimation: reanimation, playerTarget: playerTarget, selectedX: selectedX, ritualVictim: ritualVictim,
            interaction: target, announced: stackSpell, free: free);
        if (historicPermission is not null)
        {
            ResolveTriggers();
        }

        bool outlet = Driver is TableGame.Seat && TableGame.IsCounterDamageSource(spell);
        int counters = outlet && !free ? counterX : 0;
        if (counters > 0)
        {
            stackSpell = stackSpell.WithCounterX(counters);
        }

        if (Driver.Finished)
        {
            return false;
        }

        if (Driver.AnswerSpell(stackSpell, id < CommanderCount, target)
            || (target.IsModal ? !target.IsLegal : !LegalSpellTarget(stackSpell, modeTarget))
            || !LegalPlayerTarget(spell, playerTarget)
            || !LegalReanimationTarget(spell, reanimation))
        {
            TableGame.FinishAnsweredSpell(this, id);
            return false;
        }

        target.Resolve();
        Resolve(id, free: free, charge: charge, powerCounters: counters, modeTarget: modeTarget, sweepX: sweepX,
            reanimation: reanimation, playerTarget: playerTarget, removalMode: target.IsModal, announced: stackSpell);
        return true;
    }

    /// <summary>Removes the spell from its origin and records its cast before any response resolves.</summary>
    internal int TakeFromOrigin(int id, Cost? pending = null, ReadOnlySpan<int> unavailable = default,
        GraveyardCastCost? graveyardCost = null, Permanent? modeTarget = null, int? selectedX = null,
        GraveyardTarget? reanimation = null, int? playerTarget = null, Permanent? ritualVictim = null,
        TableRemoval.Target interaction = default, GoldfishCard? announced = null, bool free = false)
    {
        int manaSpent = _models.HasCounterTransform ? Mana.ConsumePayment(id, free) : 0;
        int sweepX = announced?.ChosenSearchX ?? selectedX ?? ChooseSweepX(id);
        if (announced?.ChosenSearchX is > 0)
        {
            if (!Mana.Pay(SearchManaCost(sweepX, id), reserve: pending, unavailable: unavailable))
            {
                throw new InvalidOperationException("The committed search must retain its announced mana payment.");
            }
            if (_models.HasCounterTransform)
            {
                manaSpent += Mana.ConsumePayment(id, free);
            }
        }
        // Snapshot before cast triggers or responses can announce another spell. Departed seats still count.
        int priorCasts = Driver is TableGame.Seat caster ? caster.Game.SpellsCastThisTurn : SpellsCastThisTurn;
        if (Card(id).SpellMode is { SacrificeCreature: true }
            && (modeTarget is null ? !TrySelectSpellTarget(Card(id), out modeTarget) : !LegalSpellChoice(Card(id), modeTarget)))
        {
            throw new InvalidOperationException("The additional sacrifice cost requires a controlled creature.");
        }
        if (graveyardCost is { } cost)
        {
            if (!IsCurrentGraveyardTarget(cost.Target) || !TakeFromGraveyard(id))
            {
                throw new InvalidOperationException("Announced spell has already left the graveyard.");
            }
            if (cost.ReturnCreature is { } returning)
            {
                ReturnToHand(returning);
            }
            if (cost.Flashback || cost.ReturnCreature is not null)
            {
                (_flashbackSpells ??= []).Add(id);
            }
            if (cost.Source is not null)
            {
                cost.Source.LastGraveyardCastTurn = Driver.Turn;
            }
            if (cost.Land is not null)
            {
                Remove(cost.Land);
            }
        }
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
            _extendedExile?.Remove(id);
            _freeExile?.Remove(id);
            _warpedExile?.Remove(id);
        }

        CardType types = card.Types;
        bool instantOrSorcery = card.IsInstantOrSorcerySpell;
        if (instantOrSorcery)
        {
            _instantSorceryCastsThisTurn++;
        }

        if (HasManaModels)
        {
            PayManaModelCost(id, ritualVictim);
        }
        using var pendingDraws = interaction.IsModal ? default : ReserveResolution(card);
        if (card.VariableSweep is not null)
        {
            PaySweepCost(card, sweepX);
        }
        if (card.SpellMode is { SacrificeCreature: true })
        {
            Remove(modeTarget!);
        }
        Driver.SpellCast();
        CastCardModels(id, pending, unavailable, modeTarget, sweepX, reanimation, playerTarget, priorCasts, interaction, announced);
        if (_triggers is not null)
        {
            Trigger trigger = card.IsCreature ? Trigger.CreatureCast
                : (types & CardType.Spacecraft) != 0 ? Trigger.CreatureOrSpacecraftCast
                : instantOrSorcery ? Trigger.InstantOrSorceryCast : Trigger.NoncreatureCast;
            QueueTrigger(trigger, manaSpent: manaSpent);
            if (_hasLegendaryCastEvents && card.IsLegendary && !card.IsLand)
            {
                QueueTrigger(Trigger.LegendarySpellCast, instantOrSorcery: instantOrSorcery);
            }
            if (_hasHistoricCastEvents && card.IsHistoric)
            {
                QueueTrigger(Trigger.HistoricCast, instantOrSorcery: instantOrSorcery);
            }
            ResolveTriggers();
            return sweepX;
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
        return sweepX;
    }

    /// <summary>Evaluates an approximate effect from the current state and its random stream.</summary>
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

    /// <summary>Resolves a spell, including battlefield entry and the applicable native effects.</summary>
    internal void Resolve(int id, bool entersTapped = false, bool free = false, int charge = 0, int powerCounters = 0,
        Permanent? modeTarget = null, int sweepX = 0, GraveyardTarget? reanimation = null, int? playerTarget = null,
        bool removalMode = false, GoldfishCard? announced = null)
    {
        // A search can put several lands onto the battlefield. Let the entire instruction
        // finish before the legacy pilot considers sacrificing any of them.
        bool defer = _models.HasFetchLands && !_deferFetch && Driver is not TableGame.Seat { Game.StackPilot: not null };
        if (!defer)
        {
            ResolvePlacement(id, entersTapped, free, charge, powerCounters, modeTarget: modeTarget, sweepX: sweepX,
                reanimation: reanimation, playerTarget: playerTarget, removalMode: removalMode, announced: announced);
            return;
        }
        _deferFetch = true;
        try
        {
            ResolvePlacement(id, entersTapped, free, charge, powerCounters, modeTarget: modeTarget, sweepX: sweepX,
                reanimation: reanimation, playerTarget: playerTarget, removalMode: removalMode, announced: announced);
        }
        finally
        {
            _deferFetch = false;
        }
        ActivateFetchLands();
    }

    /// <summary>Places a resolving or directly deployed card and applies its supported entry state and effects.</summary>
    private Permanent? ResolvePlacement(int id, bool entersTapped = false, bool free = false, int charge = 0,
        int powerCounters = 0, bool indestructible = false, bool queueEntryEffects = false, Permanent? modeTarget = null,
        int sweepX = 0, GraveyardTarget? reanimation = null, Permanent? attachedAura = null, int? playerTarget = null,
        bool removalMode = false, GoldfishCard? announced = null)
    {
        GoldfishCard card = Card(id);
        using var deferred = card.IsPermanent && !queueEntryEffects ? SoloTriggers?.DeferUntilRuleCompletes() : null;
        if (!PrepareReanimation(card, ref reanimation))
        {
            return null;
        }
        if (card.SpellResponse is { } response)
        {
            ResolveSpellResponse(response, playerTarget);
        }
        ResolvePlayerHexproof(card);
        Permanent? permanent = null;
        if (card.IsPermanent)
        {
            permanent = new Permanent(card, id, Driver.Turn, false, entersTapped, card.Power, Driver.OwnTurns)
            {
                TemporaryIndestructible = indestructible,
                OffspringPaid = announced?.OffspringPaid == true,
            };
            GoldfishStation.AddEntryCharge(this, permanent, charge);
            GoldfishEffects.AddPowerCounters(this, permanent, powerCounters);
            Board.Add(permanent);
            if (attachedAura is not null)
            {
                attachedAura.EnchantedCard = null;
                attachedAura.EnchantedCreature = permanent;
                permanent.AttachedAura = attachedAura;
            }
            if (card.Reanimation is { IsAura: true })
            {
                permanent.EnchantedCard = reanimation;
            }
            if (IsCommander(id))
            {
                CommanderInPlay[id] = true;
            }
        }

        // Snapshot before any entry reaction can add or remove a trigger multiplier.
        int entryCount = permanent is null ? 1 : EntryTriggerCount(permanent);
        if (permanent is not null)
        {
            EnterCardModels(permanent);
        }

        if (permanent?.Creature == true)
        {
            CreatureEntered(permanent);
            if (Driver is TableGame.Seat && TableGame.IsCounterDamageSource(card) && TableGame.OutletToughness(permanent) <= 0)
            {
                RemoveCreatures([permanent]);
            }
        }

        if (permanent is { Creature: false } && (QueuePermanentEntries(permanent) || permanent.Saga is not null))
        {
            ResolveTriggers();
        }

        Mana.Float(HasManaModels ? RitualOutput(card) : card.RitualMana);
        if (queueEntryEffects && permanent is not null)
        {
            for (int i = 0; i < card.Effects.Count; i++)
            {
                var effect = card.Effects[i];
                if (!GoldfishEffects.Matches(effect.Trigger, Trigger.Resolution) || !permanent.IsActive(effect)
                    || (effect.Kind == EffectKind.Offspring && !permanent.OffspringPaid))
                {
                    continue;
                }
                int count = card.IsEntryTrigger(i) ? entryCount : 1;
                for (int j = 0; j < count && _triggers!.BeginEvent(); j++)
                {
                    _triggers.Enqueue(this, permanent, i, null, 0);
                }
            }
        }
        else
        {
            GoldfishEffects.Apply(this, card, Trigger.Resolution, permanent, free: free, entryCount: entryCount);
        }
        if (card.VariableSearch is { } search)
        {
            ResolveVariableSearch(search, free ? 0 : sweepX);
        }
        else
        {
            ResolveEntrySearch(card, permanent, entryCount, free, queueEntryEffects);
        }
        if (permanent is not null)
        {
            FireSourceEvent(permanent, Trigger.EntersAndUpkeep, entryCount);
            if (permanent.Charge > 0)
            {
                FireFirstCharge(permanent);
            }

            CommanderEnteredOrAttacked(permanent, entryCount);
        }

        if (card.VariableSweep is not null)
        {
            ResolveVariableSweep(card, sweepX);
        }
        else
        {
            Driver.ResolveSweep(card);
        }
        ResolvePlayerLifeChange(card, playerTarget);
        if (card.Reanimation is { } rule && reanimation is not null)
        {
            ResolveReanimation(rule, permanent, reanimation, entryCount);
        }
        ResolveCardModels(id, permanent, modeTarget, removalMode, announced);
        return permanent;
    }

    /// <summary>Checks whether an approximate effect is eligible when its source enters the battlefield.</summary>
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

        entryCharge ??= GoldfishStation.IsSpacecraft(card) ? GoldfishStation.EntryCharge(this, card) : 0;
        return entryCharge.Value >= effect.MinimumCharge;
    }

    /// <summary>Places a copy and defers its entry when siblings must be placed at the same time.</summary>
    internal Permanent CopyAttacking(Permanent original, bool deferTokenBatch = false, bool deferEntry = false)
    {
        GoldfishCard card = original.Card;
        var copy = new Permanent(card, -1, Driver.Turn, false, true, card.Power, Driver.OwnTurns)
        {
            LeavesAfterCombat = true,
            ScalingController = card.ScalingToken is not null ? this : null,
        };
        GoldfishStation.AddEntryCharge(this, copy);
        Board.Add(copy);
        if (!deferEntry)
        {
            ResolveAttackingCopy(copy, deferTokenBatch);
        }

        return copy;
    }

    private void ResolveEntrySearch(GoldfishCard card, Permanent? source, int entryCount, bool free = false, bool defer = false)
    {
        int charge = source?.Charge ?? 0;
        if (source is null || (!defer && !card.HasEntrySearchTrigger))
        {
            Policy.Search.Resolve(card, charge: charge, free: free);
            return;
        }
        if (!GoldfishSearch.HasEntrySearch(card, charge, free))
        {
            return;
        }

        int count = card.HasEntrySearchTrigger ? entryCount : 1;
        for (int i = 0; i < count && !Driver.Finished; i++)
        {
            if (defer || SoloTriggers is not null || Driver is TableGame.Seat { Game.StackPilot.UseCardModels: true })
            {
                _triggers!.EnqueueEntrySearch(this, source, new GoldfishSearch.EntryTrigger(card, charge, free));
            }
            else
            {
                Policy.Search.Resolve(card, charge: charge, free: free);
            }
        }
    }

    internal void ResolveAttackingCopy(Permanent copy, bool deferTokenBatch) => ResolveCreatureCopy(copy, deferTokenBatch);

    private void ResolveCreatureCopy(Permanent copy, bool deferTokenBatch)
    {
        using var deferred = deferTokenBatch ? null : SoloTriggers?.DeferUntilRuleCompletes();
        GoldfishCard card = copy.Card;
        int entryCount = EntryTriggerCount(copy);
        if (deferTokenBatch)
        {
            CreatureEntered(copy, isToken: true, deferTokenBatch: true);
        }
        else
        {
            CreatureTokenEntered(copy, CreatureBatchAdditions());
        }

        GoldfishEffects.Apply(this, card, Trigger.Resolution, copy, entryCount: entryCount);
        ResolveEntrySearch(card, copy, entryCount);
        FireSourceEvent(copy, Trigger.EntersAndUpkeep, entryCount);
    }

    // An answer tag describes the threat, not the legal recipients of the spell.
    // Team grants use the bound spell rule instead of this single-target check.
    internal bool CanGrantHexproof(GoldfishCard spell, Permanent target)
    {
        if (target.Removed || !Board.Contains(target) || !spell.Types.HasFlag(CardType.Instant)
            || !spell.Answers.HasFlag(Answer.TargetedRemoval))
        {
            return false;
        }
        bool matches = spell.HexproofTarget switch
        {
            GoldfishTargetProfile.Subject.Creature => target.Creature,
            GoldfishTargetProfile.Subject.Artifact => target.Artifact,
            GoldfishTargetProfile.Subject.NonlandPermanent => !target.Land,
            GoldfishTargetProfile.Subject.Permanent => true,
            _ => false,
        };
        return matches && GoldfishCounterEngineCards.CanTargetFromHand(this, spell, target);
    }

    /// <summary>Chooses and spends a supported protection card when responding to an interaction.</summary>
    internal bool Protect(Answer allowed, bool stopWin = false, bool defendingSpell = false,
        GoldfishTriggerQueue.SoloCombo? combo = null, Permanent? threatened = null)
    {
        // Only prioritize answers when a free card is in hand so other decks keep their recorded play.
        bool prioritize = HasFreeWithCommander && Hand.Any(PaysNoManaWithCommander);
        // Spending life to defend a spell must leave enough to resolve the stack it protects.
        long pendingLife = 0;
        if (defendingSpell)
        {
            if (!TryForecastDrawCosts(0, out var pending))
            {
                return false;
            }
            pendingLife = pending.Life;
        }
        int best = -1;
        int bestLife = 0;
        Permanent? protectionTarget = null;
        bool rollForBest = false;
        (bool NeedsRoll, bool PaysMana) bestPriority = default;
        foreach (int id in Hand)
        {
            GoldfishCard card = Card(id);
            bool ward = defendingSpell && threatened is not null && allowed.HasFlag(Answer.TargetedRemoval)
                && (TableProtection.ProtectsPermanents(card) || CanGrantHexproof(card, threatened));
            bool needsRoll = !ward && (card.Answers & allowed) == 0;
            if (card.IsPermanent || combo?.RequiredCards.Contains(id) == true
                || (defendingSpell && ((!ward && !TableCounterspell.CanDefendAgainstRivalCounter(card)) || !MayCast(id)))
                || (needsRoll && !(stopWin && card.IsInstantSpeed && card.IsTargetedRemoval)))
            {
                continue;
            }

            Cost cost = CostToPay(id, out int tax);
            var priority = (prioritize && needsRoll, prioritize && !PaysNoManaWithCommander(id));
            int order = priority.CompareTo(bestPriority);
            if (best >= 0 && (order > 0 || (order == 0 && Policy.Compare(id, best) >= 0)))
            {
                continue;
            }
            int life = (int)Math.Min(int.MaxValue, pendingLife + GoldfishPolicy.LifeLoss(this, id));
            if (Mana.Pay(cost, tax, spend: false, effectLife: life, unavailable: combo?.Unavailable))
            {
                best = id;
                bestLife = life;
                bestPriority = priority;
                rollForBest = needsRoll;
                protectionTarget = ward && !TableProtection.ProtectsPermanents(card) ? threatened : null;
            }
        }

        if (best < 0)
        {
            return false;
        }

        if (rollForBest && PolicyRandom.NextDouble() >= PodRules.ComboRemovalChance)
        {
            return false;
        }

        if (!Mana.Pay(CostToPay(best, out int answerTax), answerTax, effectLife: bestLife, unavailable: combo?.Unavailable))
        {
            return false;
        }

        if (Card(best).SpellResponse is not null)
        {
            return Cast(best);
        }
        // A successful abstract answer has already used its interaction mode. Copies still
        // trigger cast-or-copy listeners, but neither spell can also grant its fallback.
        bool removalMode = Card(best).SpellMode is { HasRemoval: true };
        TableRemoval.Target answer = removalMode ? new(null, null, Card(best).TableInteraction) : default;
        if (_triggers?.Solo is { } solo)
        {
            return solo.Cast(new(best, Card(best), Target: answer, RemovalMode: removalMode,
                Offered: true, ProtectionTarget: protectionTarget));
        }
        TakeFromOrigin(best, interaction: answer);
        Resolve(best, removalMode: removalMode);
        return true;
    }

    /// <summary>Dispatches a trigger through the queue or directly for decks that need no queue.</summary>
    internal void Fire(Trigger trigger, int repetitions = 1)
    {
        if (_triggers is not null)
        {
            for (int i = 0; i < repetitions; i++)
            {
                QueueTrigger(trigger);
            }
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
            for (int j = 0; !source.Land && j < repetitions && !Driver.Finished; j++)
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
            if (permanent.HasProtectiveEquipment || permanent.HasSelfHexproof || permanent.Land || (!permanent.Creature && permanent.Card.PermanentMana.Amount == 0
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

    internal void CheckDetachedWearer(Permanent? host)
    {
        if (host is { Removed: false } && ((host.Planeswalker && host.LoyaltyCounters <= 0)
            || (host.Creature && GoldfishEffects.Toughness(this, host) <= 0)))
        {
            Remove(host);
        }
    }

    /// <summary>Removes the battlefield object and updates commander presence and removal totals.</summary>
    internal void RemoveFromBoard(Permanent permanent) => RemoveFromBoard(permanent, returningTransformed: false);

    private void RemoveFromBoard(Permanent permanent, bool returningTransformed)
    {
        if (Driver is TableGame.Seat { Game.StackPilot: { } pilot })
        {
            pilot.BeforeStationCrewLeaves(this, permanent);
            pilot.BeforePaymentSourceLeaves(this, permanent);
        }
        if (_models.HasCopyOrLoyaltyEvents)
        {
            _lastLoyaltyTurn?.Remove(permanent);
        }
        if (_models.HasCounterStorage && permanent.Creature && permanent.CounterCount > 0)
        {
            StoreDepartingCounters(permanent);
        }

        // Equipment can temporarily remove the planeswalker type. When it leaves,
        // a zero-loyalty host must be checked even if other counters kept it alive.
        var host = permanent.LeavesWithWearer || permanent.EquippedCreature is not { AnimatedByCounterEquipment: true }
            ? null : permanent.EquippedCreature;
        Board.Remove(permanent);
        permanent.Removed = true;
        if (_models.HasReanimation)
        {
            DetachReanimation(permanent);
        }
        CheckDetachedWearer(host);
        if (!returningTransformed && IsCommander(permanent.Id))
        {
            CommanderInPlay[permanent.Id] = false;
            Driver.RecordCommanderRemoval();
        }
    }

    /// <summary>Return all nonlands together regardless of attachment order.</summary>
    internal bool ReturnNonlandsToHand()
    {
        var returned = Board.Where(permanent => !permanent.Land).ToArray();
        DetachDepartingPairs(returned);
        foreach (var permanent in returned)
        {
            ReturnToHand(permanent);
        }
        return returned.Length > 0;
    }

    /// <summary>Removes a battlefield permanent and returns the eligible card to hand.</summary>
    internal void ReturnToHand(Permanent permanent)
    {
        RemoveFromBoard(permanent);
        // The table pilot chooses the command zone for its commanders. Tokens cease to exist.
        if (permanent.Id >= CommanderCount)
        {
            PutIntoHand(permanent.Id);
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

        return Board.Find(permanent => !permanent.Removed && !permanent.Land && permanent.LastHistoricPlayTurn != Driver.Turn
            && (HistoricPermissionIndex(permanent) >= 0
                || (_inOwnTurn && Card(id).Types.HasFlag(CardType.Artifact) && !Card(id).IsLand
                    && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.ArtifactFromTop && permanent.IsActive(effect)))));
    }

    private static int HistoricPermissionIndex(Permanent source)
    {
        var effects = source.Card.Effects;
        for (int index = 0; index < effects.Count; index++)
        {
            var effect = effects[index];
            if (effect is { Kind: EffectKind.HistoricFromTop, Trigger: Trigger.Continuous, TokenType: not null }
                && source.IsActive(effect))
            {
                return index;
            }
        }
        return -1;
    }

    /// <summary>Consumes the top-card permission and plays the land before resolving its linked trigger.</summary>
    internal void PlayLandFromTop(int id, Permanent? historicPermission)
    {
        TakeTopForPlay(historicPermission);
        EnterLand(id);
        if (historicPermission is not null)
        {
            ResolveTriggers();
        }
    }

    /// <summary>Removes the top card and records use of its historic play permission.</summary>
    internal void TakeTopForPlay(Permanent? historicPermission)
    {
        RemoveTop();
        if (historicPermission is not null)
        {
            historicPermission.LastHistoricPlayTurn = Driver.Turn;
            // Capture the reflexive trigger now. It survives both removal of the grant and a countered spell.
            int reward = HistoricPermissionIndex(historicPermission);
            if (reward >= 0)
            {
                _triggers!.Enqueue(this, historicPermission, reward, null, 0);
            }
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

        int previous = _remaining;
        int remaining = Math.Max(0, previous - count);
        // Release the milled slots before the last graveyard event can return the batch.
        _remaining = remaining;
        if (TracksGraveyard)
        {
            for (int i = previous - 1; i >= remaining; i--)
            {
                RecordGraveyardCard(_library[i], endOfBatch: i == remaining);
            }
        }
    }

    /// <summary>Records when a paired simulation first accessed the given deck slot.</summary>
    internal void RecordSlotAccess(int id) => SlotAccess?.RecordSlotAccess(id, Driver.Turn);

    /// <summary>Appends a card to the top of the remaining library.</summary>
    internal void PutOnTop(int id)
    {
        MillComboSource = null;
        _library[_remaining++] = id;
    }

    /// <summary>Shuffles the remaining library with this pilot's deck random stream.</summary>
    internal void Shuffle()
    {
        if (_script?.KeepDeckOrder != true)
        {
            _shuffle.Shuffle(_library.AsSpan(0, _remaining));
        }
    }
}
