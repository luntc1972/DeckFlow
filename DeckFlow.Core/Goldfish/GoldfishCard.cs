namespace DeckFlow.Core.Goldfish;

/// <summary>Gameplay facts for one card, classified before simulation.</summary>
public sealed record GoldfishCard
{
    /// <summary>Card name used for deck and combo matching.</summary>
    public required string Name { get; init; }

    /// <summary>Printed mana value of the playable spell face.</summary>
    public double ManaValue { get; init; }

    /// <summary>Payments required to cast the spell face.</summary>
    public Cost CastingCost { get; init; } = new();

    /// <summary>Whether the front face is a land.</summary>
    public bool IsLand { get; init; }

    /// <summary>Whether the card can be played as a land.</summary>
    public bool HasLandFace { get; init; }

    internal int? LandBackLifeCost { get; init; }

    /// <summary>Whether the land face is treated as entering untapped.</summary>
    public bool EntersUntapped { get; init; }

    /// <summary>Whether the land face is basic.</summary>
    public bool IsBasicLand { get; init; }

    /// <summary>Basic land subtypes present on the land face.</summary>
    public ManaColor LandTypes { get; init; }

    /// <summary>Allowed basic land subtypes for a ramp search.</summary>
    public ManaColor SearchedLandTypes { get; init; }

    /// <summary>Mana available once by sacrificing this permanent.</summary>
    public Mana SacrificeMana { get; init; }

    /// <summary>Mana available from the land face.</summary>
    public Mana LandMana { get; init; }

    /// <summary>Mana available from the permanent’s own tap ability.</summary>
    public Mana PermanentMana { get; init; }

    internal GoldfishLandActivation? LandActivation { get; init; }
    internal GoldfishLandChannel? LandChannel { get; init; }
    internal bool SkipsNormalUntap { get; init; }
    internal bool ChargeMana { get; init; }
    internal ManaColor DamageManaColors { get; init; }
    internal Mana RestrictedSpellMana { get; init; }
    internal ManaCondition ConditionalMana { get; init; }
    internal int ManaArtifactThreshold { get; init; }
    internal ManaColor PermanentColors { get; init; }

    /// <summary>Temporary mana produced by resolving the spell.</summary>
    public Mana RitualMana { get; init; }

    internal GoldfishRitual? Ritual { get; init; }
    internal bool IsRitual => Ritual is not null || RitualMana.Amount > 0;

    /// <summary>Lands searched onto the battlefield.</summary>
    public int LandsToBattlefield { get; init; }

    /// <summary>Lands searched into hand.</summary>
    public int LandsToHand { get; init; }

    /// <summary>Whether lands searched onto the battlefield enter tapped.</summary>
    public bool SearchedLandsEnterTapped { get; init; }

    /// <summary>Whether land ramp is limited to basic lands.</summary>
    public bool SearchesBasicLandsOnly { get; init; }

    /// <summary>Whether the spell resolves as a permanent.</summary>
    public bool IsPermanent { get; init; }

    internal bool ShufflesGraveyard => Effects.Any(effect => effect.Kind == EffectKind.ShuffleGraveyard);
    internal bool CanRemainForDescend => (IsLand || IsPermanent) && !ShufflesGraveyard;

    /// <summary>Front-face types used to match tutors.</summary>
    public CardType Types { get; init; }

    internal bool PrintedAbilitiesBound { get; init; }
    internal sealed record EvasionGrant(string Line, bool OptionalAlly, bool BeforeCombat);
    internal int? ClauseLine { get; init; }

    internal IReadOnlyList<GoldfishLoyaltyMode> LoyaltyModes { get; init; } = [];
    internal Cost? FlashbackCost { get; init; }
    internal Cost? OffspringCost { get; init; }
    internal bool OffspringPaid { get; init; }
    internal GoldfishCardSpellMode? SpellMode { get; init; }
    internal GoldfishReanimation? Reanimation { get; init; }
    internal bool IsInstantOrSorcerySpell => !IsPermanent && (Types & (CardType.Instant | CardType.Sorcery)) != 0;

    /// <summary>Whether the spell can be cast at instant speed.</summary>
    public bool IsInstantSpeed { get; init; }

    /// <summary>Whether the card is classified as targeted removal.</summary>
    public bool IsTargetedRemoval { get; init; }

    /// <summary>Whether the spell is classified as a board wipe.</summary>
    public bool IsSweeper { get; init; }

    internal int? Toughness { get; init; }
    internal bool IsPlaneswalker { get; init; }
    internal int? StartingLoyalty { get; init; }
    internal TableCounterspell.Profile? Counterspell { get; init; }
    internal TableRemoval.Interaction TableInteraction { get; init; }
    internal GoldfishSpellResponse? SpellResponse { get; init; }
    internal GoldfishCard? CounterTransformFace { get; init; }
    internal GoldfishCardStorm? Storm { get; init; }
    internal PlayerHexproofDuration PlayerHexproof { get; init; }
    internal GoldfishCardVariableSweep? VariableSweep { get; init; }
    internal GoldfishCounterDamage? CounterDamage { get; init; }

    internal GoldfishCard WithCounterX(int x) =>
        CounterDamage is { } rule ? this with { ManaValue = rule.ManaPerX * x } : this;

    internal GoldfishTargetProfile? TypedTarget { get; init; }
    internal GoldfishTargetProfile.Subject? HexproofTarget { get; init; }

    internal (TableRemoval.Interaction Interaction, IReadOnlyList<GoldfishOracleLine> FrontLines)? WithoutNewRemoval { get; init; }

    /// <summary>Events the card can stop from hand.</summary>
    public Answer Answers { get; init; }

    /// <summary>Whether the permanent provides protection on the battlefield.</summary>
    public bool HasBoardProtection { get; init; }

    /// <summary>Whether the front face is a creature.</summary>
    public bool IsCreature { get; init; }

    /// <summary>Identifies the continuous bonus on a scaling artifact creature token.</summary>
    internal GoldfishScalingToken? ScalingToken { get; init; }

    /// <summary>Creature power used in combat.</summary>
    public int Power { get; init; }

    /// <summary>Whether base power tracks the number of differently named lands.</summary>
    public bool PowerFromLandNames { get; init; }

    /// <summary>Whether the creature has a modeled form of evasion.</summary>
    public bool IsEvasive { get; init; }

    /// <summary>Whether this creature or active spacecraft flies.</summary>
    public bool HasFlying { get; init; }

    internal bool HasDefender { get; init; }
    internal bool CannotBlock { get; init; }

    /// <summary>Whether this creature can block flying attackers.</summary>
    public bool HasReach { get; init; }

    // Keep the existing table approximation for evasion other than flying.
    internal bool HasOtherEvasion { get; init; }

    internal int? TrampleCharge { get; init; }

    internal GoldfishAttackTransform? AttackTransform { get; init; }
    internal GoldfishCard? ReturnedPlaneswalker { get; init; }

    /// <summary>Whether the creature has haste.</summary>
    public bool HasHaste { get; init; }

    /// <summary>Whether the creature has vigilance.</summary>
    public bool HasVigilance { get; init; }

    /// <summary>Creature subtypes given by the type line or token instruction.</summary>
    public IReadOnlyList<string> CreatureSubtypes { get; init; } = [];

    internal bool AllCreatureTypes { get; init; }

    internal bool HasCreatureSubtype(string subtype) =>
        AllCreatureTypes || CreatureSubtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks whether the profile has the subtype or has changeling.</summary>
    internal bool IsCreatureType(string creatureType) =>
        HasChangeling || HasCreatureSubtype(creatureType);

    /// <summary>The mana cost to cycle this card from hand.</summary>
    public Cost? CyclingCost { get; init; }

    internal bool TapsOpposingCreatures { get; init; }
    internal Cost? TransmuteCost { get; init; }
    internal int? TransmuteLineIndex { get; init; }

    /// <summary>Alternative cost to cast this counter multiplier from hand for one turn.</summary>
    public Cost? WarpCost { get; init; }

    /// <summary>Untapped creatures may help pay to cast this spell.</summary>
    public bool HasConvoke { get; init; }

    /// <summary>Whether the permanent has the legendary supertype.</summary>
    public bool IsLegendary { get; init; }

    internal string? PrintedManaCost { get; init; }
    internal GoldfishSaga? Saga { get; init; }
    internal Mana ExpectedLandMana => Saga?.Chapters[0] is { Action: GoldfishChapterAction.GrantTapMana } chapter
        ? chapter.Mana : LandMana;

    internal bool IsSaga { get; init; }
    internal IReadOnlyList<GoldfishCastingRestrictions.Rule> CastingRestrictions { get; init; } = [];

    internal bool IsHistoric => IsLegendary || IsSaga || Types.HasFlag(CardType.Artifact);

    /// <summary>Colors used when this creature convokes a spell.</summary>
    public ManaColor CreatureColors { get; init; }

    /// <summary>Whether the front face has a tap ability.</summary>
    public bool HasTapAbility { get; init; }

    /// <summary>Supported tutor restriction and destination.</summary>
    public Tutor? Search { get; init; }

    internal bool CombatResponse { get; private set; }
    internal bool ExileOnResolution { get; private set; }

    internal sealed record CreatureSearch(string Cost, int MaxX, bool Graveyard, int? TeamThreshold);
    internal CreatureSearch? VariableSearch { get; private set; }
    internal int? ChosenSearchX { get; init; }

    private IReadOnlyList<Effect> _effects = Array.Empty<Effect>();

    /// <summary>Supported effects and their triggers.</summary>
    public IReadOnlyList<Effect> Effects
    {
        get => _effects;
        init
        {
            _effects = value;
            VariableSearch = value.FirstOrDefault(e => e.Kind == EffectKind.SearchForCreature)?.VariableSearch;
            CombatResponse = value.Any(effect => effect.Kind is EffectKind.ProtectUntilUntap or EffectKind.ReturnAttackers);
            ExileOnResolution = value.Any(effect => effect.ExileLine is not null);
            HasApproximateEffects = value.Any(effect => effect.Approximation is not null);
            GrantsFlash = value.Any(effect => effect is { Trigger: Trigger.Continuous, Kind: EffectKind.GrantFlash });
            GrantsRestrictedFlash = value.Any(effect => effect is { Trigger: Trigger.Continuous, Kind: EffectKind.GrantFlashLegendaryOrArtifact });
            AdditionalEntryTriggers = value.Count(effect => effect is { Trigger: Trigger.Continuous, Kind: EffectKind.AdditionalLegendaryOrArtifactEntry });
            ProtectsSpells = value.Any(effect => effect is { Trigger: Trigger.Continuous, Kind: EffectKind.SpellsUncounterable });
            HasCostReducer = value.Any(effect => effect.Kind == EffectKind.SpellsCostLess && effect.Trigger == Trigger.Continuous);
        }
    }

    internal bool GrantsFlash { get; private set; }
    internal bool GrantsRestrictedFlash { get; private set; }
    internal int AdditionalEntryTriggers { get; private set; }
    internal bool ProtectsSpells { get; private set; }
    internal bool HasApproximateEffects { get; private set; }
    internal bool HasCostReducer { get; private set; }

    /// <summary>Zero-based source line indexes, in the same order as <see cref="Effects"/>.</summary>
    public IReadOnlyList<int> EffectLineIndexes { get; init; } = Array.Empty<int>();

    // Resolution includes replacement effects and spells as well as triggered abilities.
    internal IReadOnlyList<int> EntryTriggerLines { get; init; } = [];
    internal bool HasEntrySearchTrigger { get; init; }

    internal bool IsEntryTrigger(int index) =>
        Effects[index].Trigger == Trigger.EntersOrAttacks || Effects[index].Kind == EffectKind.Fabricate
        || Effects[index] is { Trigger: Trigger.Resolution, Kind: EffectKind.DestroyPermanents or EffectKind.ExchangeHand or EffectKind.Offspring }
        || (index < EffectLineIndexes.Count && EntryTriggerLines.Contains(EffectLineIndexes[index]));

    /// <summary>Oracle lines and their reading status.</summary>
    public IReadOnlyList<GoldfishOracleLine> Lines { get; init; } = Array.Empty<GoldfishOracleLine>();

    internal IReadOnlyList<GoldfishCardRule> Rules { get; init; } = [];
    internal IReadOnlyList<string> Subtypes { get; init; } = [];

    private bool HasChangeling { get; init; }

    internal string OracleText
    {
        get;
        init
        {
            field = value;
            HasChangeling = value.Contains("Changeling", StringComparison.OrdinalIgnoreCase)
                && value.Split('\n', StringSplitOptions.TrimEntries).Any(line =>
                    line.Equals("Changeling", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Changeling (", StringComparison.OrdinalIgnoreCase));
        }
    } = "";

    /// <summary>Computes the fingerprint used to detect changes to a saved reading's Oracle text.</summary>
    public string ComputeOracleHash() =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(OracleText)));

    /// <summary>Reading status derived from the card's Oracle lines.</summary>
    public GoldfishCardStatus ReadingStatus => Lines.All(line => !line.NeedsReading && line.Status != GoldfishLineStatus.Approximate)
        ? GoldfishCardStatus.Full
        : Lines.All(line => line.Status == GoldfishLineStatus.Unread)
            ? GoldfishCardStatus.None
            : GoldfishCardStatus.Partial;

    internal bool HasApproximateReading => Lines.Any(line => line.Status == GoldfishLineStatus.Approximate);

    /// <summary>Whether the card has a supported role, threat, mana source, or effect.</summary>
    public bool IsModelled { get; init; }

    /// <summary>Additional simulation behavior handled outside the generic Oracle line parser.</summary>
    public string? SimulationNote { get; init; }

    internal bool HasModelledRole =>
        HasLandFace || IsCreature || (Types & CardType.Spacecraft) != 0 || PermanentMana.Amount > 0 || IsRitual
        || SacrificeMana.Amount > 0 || LandsToBattlefield + LandsToHand > 0 || Search is not null
        || IsTargetedRemoval || IsSweeper || HasBoardProtection || Answers != Answer.None || CounterMultiplier > 1
        || CastingRestrictions.Count != 0;

    /// <summary>Whether the number of lands searched for comes from X in the mana cost.</summary>
    public bool SearchesXLands { get; init; }

    /// <summary>Printed Station thresholds and the threshold for becoming a creature.</summary>
    public StationProfile? Station { get; init; }

    /// <summary>Multiplier this creature uses when paying a Station cost.</summary>
    public int StationMultiplier { get; init; } = 1;

    /// <summary>Untaps creatures you control the first time they tap on your turn.</summary>
    public bool UntapsFirstTap { get; init; }

    /// <summary>Multiplier for counters put on creatures or Spacecraft you control.</summary>
    public int CounterMultiplier { get; init; } = 1;

    /// <summary>Extra counters of each kind you put on your permanents this turn whenever this card becomes tapped.</summary>
    public int TapCounterBonus { get; init; }

    /// <summary>Can be cast without paying its mana cost while you control a commander.</summary>
    public bool FreeWithCommander { get; init; }

    /// <summary>Extra charge counters on Spacecraft entering under your control.</summary>
    public int SpacecraftEntryCharge { get; init; }

    /// <summary>Station thresholds in printed order and the threshold for becoming a creature.</summary>
    /// <param name="Tiers">Printed charge thresholds.</param>
    /// <param name="CreatureTier">Charge needed to become a creature, if it can.</param>
    public sealed record StationProfile(IReadOnlyList<int> Tiers, int? CreatureTier);

    /// <summary>Mana colors accepted or produced by a source.</summary>
    [Flags]
    public enum ManaColor
    {
        /// <summary>No mana colors.</summary>
        None = 0,

        /// <summary>White mana.</summary>
        White = 1,

        /// <summary>Blue mana.</summary>
        Blue = 2,

        /// <summary>Black mana.</summary>
        Black = 4,

        /// <summary>Red mana.</summary>
        Red = 8,

        /// <summary>Green mana.</summary>
        Green = 16,

        /// <summary>Colorless mana.</summary>
        Colorless = 32,
    }

    /// <summary>Card types that a tutor can match.</summary>
    [Flags]
    public enum CardType
    {
        /// <summary>No supported type.</summary>
        None = 0,

        /// <summary>Creature card.</summary>
        Creature = 1,

        /// <summary>Artifact card.</summary>
        Artifact = 2,

        /// <summary>Enchantment card.</summary>
        Enchantment = 4,

        /// <summary>Instant card.</summary>
        Instant = 8,

        /// <summary>Sorcery card.</summary>
        Sorcery = 16,

        /// <summary>Land card.</summary>
        Land = 32,

        /// <summary>Spacecraft card.</summary>
        Spacecraft = 64,

        /// <summary>Aura card.</summary>
        Aura = 128,

        /// <summary>Equipment card.</summary>
        Equipment = 256,
    }

    /// <summary>Events that a held spell can stop.</summary>
    [Flags]
    public enum Answer
    {
        /// <summary>No supported answer.</summary>
        None = 0,

        /// <summary>Counters a spell on the stack.</summary>
        Counterspell = 1,

        /// <summary>Stops targeted removal.</summary>
        TargetedRemoval = 2,

        /// <summary>Stops destroy-style removal and sweepers.</summary>
        Destroy = 4,
    }

    /// <summary>Where a tutor puts the card it finds.</summary>
    public enum Destination
    {
        /// <summary>Into hand.</summary>
        Hand = 0,

        /// <summary>On top of the library.</summary>
        LibraryTop = 1,

        /// <summary>Onto the battlefield.</summary>
        Battlefield = 2,
    }

    internal sealed record PrintedCosts(int CreatureCounters, bool SacrificeSelf, int? MaxHand, GoldfishCardFilter? Find,
        int? SacrificeLandAtLife = null);

    internal enum RecoveryFilter
    {
        Historic,
        Artifact,
        Creature,
    }

    /// <summary>Supported changes to the game state.</summary>
    public enum EffectKind
    {
        /// <summary>Draws cards.</summary>
        Draw = 0,

        /// <summary>Creates creature tokens.</summary>
        Tokens = 1,

        /// <summary>Deals damage to or drains each opponent.</summary>
        OpponentLifeLoss = 2,

        /// <summary>Adds power to creatures you control.</summary>
        TeamPump = 3,

        /// <summary>Creates Treasure tokens that can each pay for one colored mana.</summary>
        Treasure = 4,

        /// <summary>Adds charge counters to the source.</summary>
        Charge = 5,

        /// <summary>Reveals the top card and plays it or draws it.</summary>
        RevealTop = 6,

        /// <summary>Adds life to your life total.</summary>
        LifeGain,

        /// <summary>Subtracts life from your life total.</summary>
        LifeLoss,

        /// <summary>Subtracts life from one opponent.</summary>
        TargetOpponentLifeLoss,

        /// <summary>Plays the top land tapped or draws the top card.</summary>
        RevealLandOrDraw,

        /// <summary>Finds a spell to cast or keep.</summary>
        Discover,

        /// <summary>Allows an additional land play.</summary>
        AdditionalLand,

        /// <summary>Adds charge counters to the Spacecraft selected by the policy.</summary>
        TargetCharge,

        /// <summary>Permanently adds power to the source.</summary>
        SourceCounter,

        /// <summary>Puts lands from hand onto the battlefield without using a land play.</summary>
        LandsFromHand,

        /// <summary>Allows land plays from the top of the library.</summary>
        LandsFromTop,

        /// <summary>Deals combat damage in both damage steps.</summary>
        DoubleStrike,

        /// <summary>Gains life equal to the damage dealt.</summary>
        Lifelink,

        /// <summary>Deals damage to rivals as poison counters.</summary>
        Infect,

        /// <summary>Adds poison counters when combat damage is dealt.</summary>
        Toxic,

        /// <summary>Adds temporary power when you cast a noncreature spell.</summary>
        Prowess,

        /// <summary>Adds temporary power to a lone attacker.</summary>
        Exalted,

        /// <summary>Adds temporary power to each other attacker.</summary>
        BattleCry,

        /// <summary>Creates temporary attacking tokens.</summary>
        Mobilize,

        /// <summary>Creates temporary attacking copies against the other rivals.</summary>
        Myriad,

        /// <summary>Creates evasive creature tokens when the source dies.</summary>
        Afterlife,

        /// <summary>Chooses between source counters and creature tokens on entry.</summary>
        Fabricate,

        /// <summary>Put the first matching lands from the library onto the battlefield.</summary>
        RevealLands,
        /// <summary>Exile cards and put the permanents onto the battlefield.</summary>
        ExilePermanents,
        /// <summary>Exile a card that can be played this turn.</summary>
        PlayExiledTop,
        /// <summary>Put a +1/+1 counter on the commander that caused the event.</summary>
        CommanderCounter,

        /// <summary>Lands enter untapped while the source is on the battlefield.</summary>
        UntappedLands,

        /// <summary>Search for a Spacecraft that enters with charge counters.</summary>
        ChargedSpacecraftSearch,

        /// <summary>Put a creature or Spacecraft from hand into play with land-based counters.</summary>
        DeployFromHand,

        /// <summary>Create a Clue.</summary>
        Investigate,

        /// <summary>Add counters to permanents and opponents that already have them.</summary>
        Proliferate,

        /// <summary>Double proliferate while the source is on the battlefield.</summary>
        DoubleProliferate,

        /// <summary>Reveal the next card and give the exploring creature a counter or a land.</summary>
        Explore,

        /// <summary>Untapped legendary creatures can be tapped for mana.</summary>
        LegendaryCreatureMana,

        /// <summary>Creates Food tokens.</summary>
        Food,

        /// <summary>Creates Blood tokens.</summary>
        Blood,

        /// <summary>Reduces the generic mana required by eligible spells.</summary>
        SpellsCostLess,

        /// <summary>Trade an artifact creature for a noncreature artifact from the library.</summary>
        ArtifactSearch,

        /// <summary>Put counters on another target creature controlled by the source's controller.</summary>
        OtherCreatureCounter,

        /// <summary>Put foreshadow counters on the source.</summary>
        ForeshadowCounter,

        /// <summary>Adds mana that can be spent as any color.</summary>
        ColoredMana,

        /// <summary>Permits a historic play from the library and creates Food when used.</summary>
        HistoricFromTop,

        /// <summary>Set the base power and toughness of controlled noncreature artifacts until end of turn.</summary>
        AnimateArtifacts,

        /// <summary>Grant flying to the controller's other artifact creatures while the source remains.</summary>
        GrantArtifactFlying,

        /// <summary>Apply an ordered replacement to a token creation event.</summary>
        ReplaceTokens,

        /// <summary>Gives the source a bonus for each noncreature token its controller controls.</summary>
        NoncreatureTokenPump = ReplaceTokens + 2,

        /// <summary>Creates the controller's choice of a Clue, Food, or Treasure.</summary>
        ChooseResource,

        /// <summary>Applies the next reward in a per-turn sequence when this trigger resolves.</summary>
        ResolutionSequence,

        /// <summary>Put a counter on this creature if an entering creature has greater power or toughness.</summary>
        Evolve,

        /// <summary>Investigate once for each counter placed on this creature in the event.</summary>
        InvestigateFromCounters,

        /// <summary>Put a counter on a target creature controlled by the source's controller.</summary>
        TargetCreatureCounter,

        /// <summary>Double the +1/+1 counters on the controller's creatures.</summary>
        DoubleCreatureCounters,

        /// <summary>Pay the life just gained to draw that many cards.</summary>
        DrawWithGainedLife,

        /// <summary>Each opposing seat discards a card from its hand.</summary>
        OpponentsDiscard,

        /// <summary>Makes the source and optionally one other target creature unblockable this turn.</summary>
        GrantEvasion,

        /// <summary>Lets the controller tap an untapped artifact for a specified mana color.</summary>
        ArtifactTapMana,

        /// <summary>Offers the drawing opponent a payment before creating Treasure.</summary>
        OpponentDrawTax,

        /// <summary>Pay the upkeep echo cost or sacrifice the source.</summary>
        Echo,

        /// <summary>Sacrifice an artifact to put a counter on a target creature.</summary>
        SacrificeArtifactForCounter,

        /// <summary>Mill each opponent for the number of eligible permanent entries.</summary>
        MillOpponents,

        /// <summary>Discard a card to add the specified mana, paying any seed and tap costs first.</summary>
        DiscardMana,

        /// <summary>Allow controlled tokens to tap for one mana of the specified color.</summary>
        GrantTokenMana = 69,

        /// <summary>Sacrifice Food to draw a card.</summary>
        SacrificeFoodForDraw = 71,


        /// <summary>Positive combat damage can destroy a creature regardless of its toughness.</summary>
        Deathtouch,

        /// <summary>Prevents destruction from combat damage.</summary>
        CombatIndestructible,

        /// <summary>Flip a coin on an own-turn spell to return as a planeswalker or take damage.</summary>
        CoinTransform,

        /// <summary>Give poison counters to each living opponent.</summary>
        PoisonEachOpponent,

        /// <summary>Surveil, then draw and lose life for each card kept.</summary>
        SurveilThenDraw,
        /// <summary>Grants haste and shroud to the equipped creature.</summary>
        EquippedHasteShroud,
        /// <summary>Grants haste and hexproof to the equipped creature.</summary>
        EquippedHasteHexproof,
        /// <summary>Grants the equipped creature +1/+1 for each counter on it.</summary>
        EquippedCounterBonus,
        /// <summary>Makes the wearer a creature and removes the planeswalker type.</summary>
        EquippedCreature,
        /// <summary>Attaches this Equipment to a planeswalker its controller controls.</summary>
        EquipPlaneswalker,
        /// <summary>Attaches this Equipment to a creature its controller controls.</summary>
        Equip,

        /// <summary>Return a targeted card from the controller's graveyard to hand.</summary>
        GraveyardToHand,

        /// <summary>Have the defending player sacrifice permanents when this creature attacks.</summary>
        Annihilator,

        /// <summary>Shuffle the owner's current graveyard into their library.</summary>
        ShuffleGraveyard,

        /// <summary>Shuffles, then exiles the top card to play without paying its mana cost this turn.</summary>
        ShuffleExile,

        /// <summary>Searches the library for a matching card, puts it into hand and shuffles.</summary>
        SearchToHand,

        /// <summary>Deal damage to a targeted player and gain life if the target remains legal.</summary>
        DamageAnyTarget,

        /// <summary>Return the same graveyard object as an enchantment, without its creature type.</summary>
        ReturnAsEnchantment,

        /// <summary>Lose life and create a Treasure in a single trigger.</summary>
        LoseLifeAndCreateTreasure,

        /// <summary>Permit casting spells as though they had flash.</summary>
        GrantFlash,

        /// <summary>Permit casting legendary or artifact spells as though they had flash.</summary>
        GrantFlashLegendaryOrArtifact,

        /// <summary>Repeat supported entry triggers caused by a legendary permanent or artifact.</summary>
        AdditionalLegendaryOrArtifactEntry,

        /// <summary>Prevent countering spells controlled by the permanent's controller.</summary>
        SpellsUncounterable,

        /// <summary>Tap for mana of one color equal to current charge.</summary>
        ManaEqualToCharge,

        /// <summary>Cast a permanent spell from the graveyard once per turn by sacrificing a land.</summary>
        CastFromGraveyard,

        /// <summary>Give this source and creatures you control hexproof during your turn.</summary>
        HexproofDuringYourTurn,

        /// <summary>Phase out this permanent and an optional targeted creature you control.</summary>
        PhaseOutWithAlly,

        /// <summary>Protect the player and phase out their permanents until their next turn.</summary>
        ProtectUntilUntap,

        /// <summary>Return all attacking creatures to hand.</summary>
        ReturnAttackers,

        /// <summary>Prevent opponents from targeting this permanent.</summary>
        SelfHexproof,

        /// <summary>Destroy an optional targeted permanent or a defined group.</summary>
        DestroyPermanents,

        /// <summary>Deal a fixed amount of damage to an optional targeted permanent.</summary>
        DamagePermanent,

        /// <summary>May discard the hand, then draw a card for each card discarded.</summary>
        ExchangeHand,

        /// <summary>Deal the combat damage amount to the other opponents.</summary>
        DamageOtherOpponents,

        /// <summary>Deal combat damage only in the first damage step when combat is split.</summary>
        FirstStrike,

        /// <summary>Add counters after a qualifying mana payment, then check for transformation.</summary>
        CounterTransform,

        /// <summary>Deal damage to each opponent based on noncreature, nonland graveyard cards.</summary>
        DamageByGraveyard,

        /// <summary>Offer a payment on resolution to drain opponents.</summary>
        PayForDrain,

        /// <summary>Make matching permanents enter tapped under opposing control.</summary>
        OpposingEntryTapped,

        /// <summary>Choose one or more modes with life loss and resolve them in printed order.</summary>
        ChooseLifeModes,

        /// <summary>Allows life in place of individual mana symbols of the specified color.</summary>
        LifeForMana,

        /// <summary>Creates a 1/1 token copy if the optional additional cost was paid.</summary>
        Offspring,

        /// <summary>Enable the source's harnessed abilities while it stays on the battlefield.</summary>
        Harness,

        /// <summary>Exile another controlled nonland permanent and return it immediately.</summary>
        BlinkOtherPermanent,

        /// <summary>Return a targeted creature card from the controller's graveyard.</summary>
        ReturnCreatureCard,

        /// <summary>Cast one artifact spell from the library on each of your turns.</summary>
        ArtifactFromTop = 118,

        /// <summary>Pay the alternate graveyard cost and return a creature to cast this spell.</summary>
        BeamMeUp,

        /// <summary>Tap this permanent to prevent a creature from being blocked this turn.</summary>
        TapForEvasion,

        /// <summary>Pay an optional cost to make a printed artifact creature token.</summary>
        PaidArtifactCreature,

        /// <summary>Resolve ordered rewards for each opponent meeting a turn threshold.</summary>
        PerOpponentRewards,

        /// <summary>Return a targeted permanent card from the graveyard to the battlefield.</summary>
        GraveyardToBattlefield,
        /// <summary>Look at the next cards of the library and order them.</summary>
        ReorderLibrary,
        /// <summary>Draw and put the source on top of the library.</summary>
        DrawThenTop,
        /// <summary>Draw, then pay life or put drawn cards back.</summary>
        DrawThenPayOrTop,
        /// <summary>Search for a creature within the chosen mana value.</summary>
        SearchForCreature,

        /// <summary>Skips discarding down to hand size.</summary>
        NoMaximumHandSize,
        /// <summary>Pays to gain the next class level.</summary>
        GainLevel,
        /// <summary>Puts power counters on a controlled creature after a draw.</summary>
        DrawCounters,
        /// <summary>Places power counters based on draws above a threshold.</summary>
        ExtraDrawCounters,
        /// <summary>Stores counters that were on a departing creature.</summary>
        StoreCounters,
        /// <summary>Moves the source's counters to a target creature.</summary>
        MoveCounters,

        /// <summary>Add one occurrence to a qualifying triggered ability.</summary>
        AdditionalTrigger,

        /// <summary>Choose an existing counter on a target permanent and add another.</summary>
        AddExistingCounter,

        /// <summary>Enter with time counters and remove one each upkeep while any remain.</summary>
        RemoveTimeCounter,

        /// <summary>Sacrifice this permanent if it remains on the battlefield.</summary>
        SacrificeSource,

        /// <summary>Produce a combination of mana based on current power during the controller's turn.</summary>
        PowerMana,

        /// <summary>Tap to copy a controlled instant or sorcery spell after enough casts.</summary>
        CopyControlledSpell,
    }

    /// <summary>When an effect applies.</summary>
    public enum Trigger
    {
        /// <summary>On spell resolution or entering the battlefield.</summary>
        Resolution = 0,

        /// <summary>At upkeep.</summary>
        TurnStart = 1,

        /// <summary>At the beginning of combat on your turn.</summary>
        CombatStart = 2,

        /// <summary>At your end step.</summary>
        EndStep = 3,

        /// <summary>When this creature attacks.</summary>
        SelfAttack = 4,

        /// <summary>When creatures you control attack.</summary>
        TeamAttack = 5,

        /// <summary>When you cast a spell.</summary>
        SpellCast = 6,

        /// <summary>When you cast an instant or sorcery spell.</summary>
        InstantOrSorceryCast = 7,

        /// <summary>When you cast a noncreature spell.</summary>
        NoncreatureCast = 8,

        /// <summary>When a land enters under your control.</summary>
        Landfall = 9,

        /// <summary>While the source is on the battlefield.</summary>
        Continuous = 10,

        /// <summary>When the source deals combat damage to a player.</summary>
        CombatDamage = 11,

        /// <summary>When the source enters or attacks.</summary>
        EntersOrAttacks = 12,

        /// <summary>When a creature you control dies.</summary>
        CreatureDies,

        /// <summary>When another creature you control dies.</summary>
        OtherCreatureDies,

        /// <summary>When a creature enters under your control.</summary>
        CreatureEnters,

        /// <summary>When another creature enters under your control.</summary>
        OtherCreatureEnters,

        /// <summary>When you draw a card.</summary>
        CardDrawn,

        /// <summary>When you draw your second card this turn.</summary>
        SecondCardDrawn,

        /// <summary>When you gain life.</summary>
        LifeGained,

        /// <summary>When you cast a creature spell.</summary>
        CreatureCast,

        /// <summary>When you cast a creature or Spacecraft spell.</summary>
        CreatureOrSpacecraftCast,

        /// <summary>When you pay to activate the ability.</summary>
        Activation,

        /// <summary>When an opponent loses life.</summary>
        OpponentLifeLost,

        /// <summary>The source enters or its controller starts an upkeep.</summary>
        EntersAndUpkeep,
        /// <summary>A commander controlled by the player enters or attacks.</summary>
        CommanderEntersOrAttacks,
        /// <summary>The source receives charge counters for the first time this turn.</summary>
        FirstCharge,

        /// <summary>A Clue is sacrificed.</summary>
        ClueSacrificed,

        /// <summary>Fires for each artifact token made by this player.</summary>
        TokenMade,

        /// <summary>Fires for each artifact token sacrificed by this player.</summary>
        TokenSacrificed,

        /// <summary>Fires when an opponent casts a spell.</summary>
        OpponentCastsSpell,

        /// <summary>On a historic spell cast, once each turn for this permanent.</summary>
        HistoricCastOnceEachTurn,

        /// <summary>When you create any token, including creature tokens.</summary>
        AnyTokenMade,

        /// <summary>When one or more +1/+1 counters are put on this creature.</summary>
        SelfCountersAdded,

        /// <summary>One card was discarded by the source's controller.</summary>
        OwnCardDiscarded,

        /// <summary>One card was discarded by any player.</summary>
        AnyCardDiscarded,

        /// <summary>A single player discarded one or more cards together.</summary>
        DiscardBatch,

        /// <summary>Fires once for a card an opposing table seat successfully draws.</summary>
        OpponentDrawsCard,

        /// <summary>When another permanent enters under the controller of this source.</summary>
        OtherPermanentEnters,

        /// <summary>Fires on casting a legendary spell, before it can be countered.</summary>
        LegendarySpellCast,

        /// <summary>Fires once when a batch of one or more tokens enters under the player's control.</summary>
        TokenBatchEntered,

        /// <summary>Fires when another nontoken creature enters under the controller's control.</summary>
        OtherNontokenCreatureEnters,

        /// <summary>When this card goes to its owner's graveyard from any zone.</summary>
        GraveyardFromAnywhere,

        /// <summary>When this permanent dies as a creature.</summary>
        DiesAsCreature,

        /// <summary>When a controlled creature or artifact enters, including the source.</summary>
        CreatureOrArtifactEnters,

        /// <summary>When any player casts their second spell of the turn.</summary>
        PlayerSecondSpell,

        /// <summary>When this permanent moves from the battlefield to its owner's graveyard.</summary>
        SelfDies,

        /// <summary>At the beginning of the first main phase.</summary>
        FirstMain,

        /// <summary>Once per artifact creature dealing combat damage to a player.</summary>
        ArtifactCreatureCombatDamage,

        /// <summary>When this source or another nontoken legendary permanent enters under its controller.</summary>
        SelfOrOtherNontokenLegendaryEnters,

        /// <summary>When the controller casts a historic spell.</summary>
        HistoricCast,

        /// <summary>At the beginning of the controller's draw step.</summary>
        DrawStep,

        /// <summary>When a Class reaches the specified level.</summary>
        ClassLevel,

        /// <summary>When the controller casts or copies an instant or sorcery spell.</summary>
        CastOrCopyInstantOrSorcery,

        /// <summary>When the final time counter leaves this source.</summary>
        LastTimeCounterRemoved,

        /// <summary>When the controller casts their second spell of a turn.</summary>
        OwnSecondSpell,
    }

    /// <summary>Available mana and its eligible colors.</summary>
    /// <param name="Colors">Colors available for each unit of mana.</param>
    /// <param name="Amount">Number of units available.</param>
    public readonly record struct Mana(ManaColor Colors, int Amount)
    {
        internal bool OneColorOutput { get; init; }
        internal bool ConsumesCharge { get; init; }
        internal bool LegendaryColorChoice { get; init; }
        internal bool InstantOrSorceryOnly { get; init; }
        internal bool NoncreatureSpellOnly { get; init; }
        internal bool SacrificesLand { get; init; }
        internal ManaColor NativeTapColors { get; init; }
        internal ManaColor MergedTapColors { get; init; }
        internal ManaColor GrantedTapAlternative { get; init; }
        internal bool UsesTapGrant { get; init; }
        internal bool SpendLastForGeneric { get; init; }
    }

    /// <summary>One mana symbol with one or more permitted payments.</summary>
    /// <param name="Colors">Colors that pay the symbol with one mana.</param>
    /// <param name="GenericAlternative">Generic mana required by a two-brid symbol, or zero.</param>
    public readonly record struct Symbol(ManaColor Colors, int GenericAlternative = 0);

    /// <summary>Mana and life required to cast a spell.</summary>
    public sealed record Cost
    {
        internal bool InstantOrSorcerySpell { get; init; }
        // One-based slot associates a committed payment with its exact noncreature spell.
        internal int NoncreatureSpellSlot { get; init; }
        internal bool LegendarySpell { get; init; }

        /// <summary>Whether the printed mana cost contains X.</summary>
        public bool HasX { get; init; }

        /// <summary>Generic mana required in addition to the symbols.</summary>
        public int Generic { get; init; }

        /// <summary>Symbols to match against available mana.</summary>
        public IReadOnlyList<Symbol> Symbols { get; init; } = Array.Empty<Symbol>();

        /// <summary>Life required by Phyrexian symbols.</summary>
        public int Life { get; init; }

        /// <summary>Whether the printed cost can be cast using the modeled payments.</summary>
        public bool IsPayable { get; init; } = true;
    }

    internal enum ManaCondition
    {
        None,
        LegendaryColors,
        MinimumArtifacts,
        LegendarySpell,
        NoncreatureSpell,
    }

    /// <summary>A supported search of the library.</summary>
    /// <param name="Types">Allowed types. None permits any card.</param>
    /// <param name="MaximumManaValue">Maximum mana value, if restricted.</param>
    /// <param name="Destination">Where the found card goes.</param>
    /// <param name="EntersTapped">Whether a card put onto the battlefield enters tapped.</param>
    public sealed record Tutor(CardType Types, int? MaximumManaValue, Destination Destination, bool EntersTapped = false)
    {
        /// <summary>Exact name of a card that the search can find.</summary>
        public string? CardName { get; init; }

        /// <summary>Whether the search can find a basic land.</summary>
        public bool BasicLand { get; init; }

        /// <summary>When the search takes place.</summary>
        public Trigger Trigger { get; init; }

        /// <summary>Charge counters required before this search can occur.</summary>
        public int MinimumCharge { get; init; }
    }

    /// <summary>A supported effect and when it applies.</summary>
    /// <param name="Kind">The change to make.</param>
    /// <param name="Trigger">When to apply the change.</param>
    /// <param name="Amount">Number of cards, tokens, life, or points of bonus power.</param>
    /// <param name="TokenPower">Power per token, for token creation.</param>
    /// <param name="UntilEndOfTurn">Whether a team pump expires at end of turn.</param>
    public sealed record Effect(EffectKind Kind, Trigger Trigger, int Amount, int TokenPower = 0, bool UntilEndOfTurn = false)
    {
        internal TableRemoval.Victims OptionalTarget { get; init; }
        internal bool TappedCreaturesOnly { get; init; }

        internal GoldfishCoinFlip? CoinFlip { get; init; }
        internal GoldfishApproximation? Approximation { get; init; }
        internal GoldfishTokenType? TokenType { get; init; }
        internal string? ExileLine { get; init; }
        internal bool PhaseFirstEligible { get; init; }
        internal EvasionGrant? Evasion { get; init; }
        internal bool TokensEnterTapped { get; init; }
        internal ManaColor ArtifactTapColor { get; init; }
        internal ManaColor TokenTapColor { get; init; }
        internal ManaColor PowerManaColors { get; init; }
        internal int DamageEachOpponent { get; init; }
        internal bool ThroughNextOwnTurn { get; init; }
        internal ManaColor DiscardManaColor { get; init; }
        internal GoldfishLandActivation? TargetedTap { get; init; }
        internal GoldfishCard? GrantedToken { get; init; }
        internal Cost? PrintedMana { get; init; }
        internal int RequiredClassLevel { get; init; }
        internal Cost? LevelCost { get; init; }
        internal Cost? DiscardManaSeed { get; init; }
        internal int TriggerLifeLoss { get; init; }
        internal ManaColor LifePaymentColor { get; init; }
        internal Cost? OffspringCost { get; init; }
        internal bool RequiresHarness { get; init; }
        internal bool ActivationExilesCreature { get; init; }
        internal PrintedCosts? PrintedActivation { get; init; }
        internal bool GraveyardSacrificeLand { get; init; }
        internal int? GraveyardMaximumManaValue { get; init; }
        internal GoldfishTokenReplacement? Replacement { get; init; }
        internal IReadOnlyList<GoldfishResourceChoice>? Choices { get; init; }
        internal int ActivationFoodCost { get; init; }
        internal RecoveryFilter RecoveryTarget { get; init; }
        internal int MaximumTargetManaValue { get; init; }
        internal ManaColor CounterManaColor { get; init; }
        internal int DiscardUnlessDifferentLandNames { get; init; }
        internal bool OptionalDraw { get; init; }
        internal GoldfishSpellFilter SpellFilter { get; init; }

        /// <summary>Whether a team pump applies only to other creatures.</summary>
        public bool ExcludesSource { get; init; }

        /// <summary>Creature subtype required by a team pump, if any.</summary>
        internal string? CreatureType { get; init; }

        /// <summary>Whether lands put onto the battlefield by this effect enter tapped.</summary>
        public bool LandsEnterTapped { get; init; }

        /// <summary>Land placement instruction following an activated draw.</summary>
        public Effect? LandFollowup { get; init; }

        /// <summary>Charge counters required on the source.</summary>
        public int MinimumCharge { get; init; }

        /// <summary>Whether the pump applies only to Spacecraft creatures.</summary>
        public bool SpacecraftOnly { get; init; }

        /// <summary>Whether the amount equals the combat damage dealt.</summary>
        public bool AmountFromDamage { get; init; }

        /// <summary>Whether the amount comes from the event that triggered the ability.</summary>
        public bool AmountFromLifeEvent { get; init; }

        /// <summary>Minimum permanent cards in the graveyard at trigger and resolution.</summary>
        public int MinimumGraveyardPermanents { get; init; }

        internal int MinimumManaSpent { get; init; }
        internal int TransformAt { get; init; }

        /// <summary>Life gained as part of a fixed drain, or zero for no fixed gain.</summary>
        public int DrainLifeGain { get; init; }

        /// <summary>Whether the drain gains the total life lost.</summary>
        public bool GainLifeLost { get; init; }

        /// <summary>Mandatory life loss after drawing the cards.</summary>
        public int DrawLifeLoss { get; init; }

        internal bool WinIfLibraryEmpty { get; init; }
        internal bool WinsByDrawing(int remaining) => WinIfLibraryEmpty && remaining <= Amount;

        internal CreatureSearch? VariableSearch { get; init; }
        internal int LifeReserve { get; init; }

        /// <summary>Whether this end-step ability also observes rival turns.</summary>
        internal bool EachEndStep { get; init; }

        /// <summary>Actions in one end-step ability, counted independently at resolution.</summary>
        internal IReadOnlyList<GoldfishEndStepReward>? EndStepRewards { get; init; }

        /// <summary>Artifact threshold checked as a triggered ability triggers and resolves.</summary>
        internal int MinimumArtifacts { get; init; }

        /// <summary>Intervening condition on damage to each opponent at an end step.</summary>
        internal GoldfishEndStepDamage? EndStepDamage { get; init; }

        /// <summary>Minimum life gained this turn to draw the cards.</summary>
        internal int MinimumLifeGained { get; init; }
        internal GoldfishReward[]? Rewards { get; init; }
        internal int ModeLifeReserve { get; init; }
        internal Cost? TriggerPayment { get; init; }
        internal CardType AffectedTypes { get; init; }

        internal bool TriggeredByInstantOrSorcery { get; init; }
        internal string? TriggerSourceType { get; init; }
        internal string? OtherTriggerSourceType { get; init; }

        /// <summary>Mana cost of an activated effect.</summary>
        public Cost? ActivationCost { get; init; }

        /// <summary>Foreshadow counters removed from the source to activate this effect.</summary>
        public int ActivationForeshadowCost { get; init; }

        /// <summary>The subtype of untapped creatures tapped to pay the cost.</summary>
        public string? ActivationSubtype { get; init; }

        /// <summary>The number of creatures tapped to pay the cost.</summary>
        public int ActivationCreatures { get; init; }

        /// <summary>Explicit creature subtypes for the created token.</summary>
        public string TokenSubtypes { get; init; } = "";

        /// <summary>Explicit colors for the created token.</summary>
        public ManaColor TokenColors { get; init; }

        /// <summary>Whether activating the effect taps its source.</summary>
        public bool ActivationTaps { get; init; }

        /// <summary>Whether this amount comes from X in the mana cost and is zero on a free cast.</summary>
        public bool AmountFromX { get; init; }

        /// <summary>Whether the amount uses the source's current power when the effect resolves.</summary>
        public bool AmountFromSourcePower { get; init; }

        internal int? Toughness { get; init; }
    }
}
