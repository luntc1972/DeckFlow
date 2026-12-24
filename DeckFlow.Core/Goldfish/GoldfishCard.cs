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

    /// <summary>Temporary mana produced by resolving the spell.</summary>
    public Mana RitualMana { get; init; }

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

    /// <summary>Front-face types used to match tutors.</summary>
    public CardType Types { get; init; }

    /// <summary>Whether the spell can be cast at instant speed.</summary>
    public bool IsInstantSpeed { get; init; }

    /// <summary>Whether the card is classified as targeted removal.</summary>
    public bool IsTargetedRemoval { get; init; }

    /// <summary>Whether targeted removal uses destruction.</summary>
    public bool IsDestroyRemoval { get; init; }

    /// <summary>Whether the spell is classified as a board wipe.</summary>
    public bool IsSweeper { get; init; }

    /// <summary>Events the card can stop from hand.</summary>
    public Answer Answers { get; init; }

    /// <summary>Whether the permanent provides protection on the battlefield.</summary>
    public bool HasBoardProtection { get; init; }

    /// <summary>Whether the front face is a creature.</summary>
    public bool IsCreature { get; init; }

    /// <summary>Creature power used in combat.</summary>
    public int Power { get; init; }

    /// <summary>Whether the creature has a modeled form of evasion.</summary>
    public bool IsEvasive { get; init; }

    /// <summary>Whether the creature has haste.</summary>
    public bool HasHaste { get; init; }

    /// <summary>Whether the creature has vigilance.</summary>
    public bool HasVigilance { get; init; }

    /// <summary>Whether the front face has a tap ability.</summary>
    public bool HasTapAbility { get; init; }

    /// <summary>Supported tutor restriction and destination.</summary>
    public Tutor? Search { get; init; }

    /// <summary>Supported effects and their triggers.</summary>
    public IReadOnlyList<Effect> Effects { get; init; } = Array.Empty<Effect>();

    /// <summary>Zero-based source line indexes, in the same order as <see cref="Effects"/>.</summary>
    public IReadOnlyList<int> EffectLineIndexes { get; init; } = Array.Empty<int>();

    /// <summary>Oracle lines and their reading status.</summary>
    public IReadOnlyList<GoldfishOracleLine> Lines { get; init; } = Array.Empty<GoldfishOracleLine>();

    /// <summary>Reading status derived from the card's Oracle lines.</summary>
    public GoldfishCardStatus ReadingStatus => Lines.All(line => line.Status == GoldfishLineStatus.Read)
        ? GoldfishCardStatus.Full
        : Lines.All(line => line.Status == GoldfishLineStatus.Unread)
            ? GoldfishCardStatus.None
            : GoldfishCardStatus.Partial;

    /// <summary>Whether the card has a supported role, threat, mana source, or effect.</summary>
    public bool IsModelled { get; init; }

    /// <summary>Whether the number of lands searched for comes from X in the mana cost.</summary>
    public bool SearchesXLands { get; init; }

    /// <summary>Printed Station thresholds and the threshold for becoming a creature.</summary>
    public StationProfile? Station { get; init; }

    /// <summary>Multiplier this creature uses when paying a Station cost.</summary>
    public int StationMultiplier { get; init; } = 1;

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
    }

    /// <summary>Available mana and its eligible colors.</summary>
    /// <param name="Colors">Colors available for each unit of mana.</param>
    /// <param name="Amount">Number of units available.</param>
    public readonly record struct Mana(ManaColor Colors, int Amount);

    /// <summary>One mana symbol with one or more permitted payments.</summary>
    /// <param name="Colors">Colors that pay the symbol with one mana.</param>
    /// <param name="GenericAlternative">Generic mana required by a two-brid symbol, or zero.</param>
    public readonly record struct Symbol(ManaColor Colors, int GenericAlternative = 0);

    /// <summary>Mana and life required to cast a spell.</summary>
    public sealed record Cost
    {
        /// <summary>Generic mana required in addition to the symbols.</summary>
        public int Generic { get; init; }

        /// <summary>Symbols to match against available mana.</summary>
        public IReadOnlyList<Symbol> Symbols { get; init; } = Array.Empty<Symbol>();

        /// <summary>Life required by Phyrexian symbols.</summary>
        public int Life { get; init; }

        /// <summary>Whether the printed cost can be cast using the modeled payments.</summary>
        public bool IsPayable { get; init; } = true;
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
        /// <summary>Whether a team pump applies only to other creatures.</summary>
        public bool ExcludesSource { get; init; }

        /// <summary>Charge counters required on the source.</summary>
        public int MinimumCharge { get; init; }

        /// <summary>Whether the pump applies only to Spacecraft creatures.</summary>
        public bool SpacecraftOnly { get; init; }

        /// <summary>Whether the amount equals the combat damage dealt.</summary>
        public bool AmountFromDamage { get; init; }

        /// <summary>Whether this amount comes from X in the mana cost and is zero on a free cast.</summary>
        public bool AmountFromX { get; init; }
    }
}
