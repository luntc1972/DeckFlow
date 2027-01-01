namespace DeckFlow.Core.Goldfish;

/// <summary>Connects a player simulation to its solo or shared-table game state.</summary>
internal interface IGoldfishDriver
{
    int Turn { get; }
    int OwnTurns { get; }
    int LivingOpponents { get; }
    bool HasPoisonedOpponent { get; }
    double Life { get; }
    bool Finished { get; }
    bool ShouldHoldAnswers { get; }
    bool CanAttemptCombos { get; }
    bool RequiresCastProgress { get; }
    bool KeepsReserveUntapped { get; }

    /// <summary>Records a loss when the player attempts to draw from an empty library.</summary>
    void EmptyLibrary();
    /// <summary>Mills opponents for the eligible permanent entries under your control.</summary>
    void MillOpponents(int count) { }

    /// <summary>Routes the player's discard event to the appropriate triggered abilities.</summary>
    void CardsDiscarded(GoldfishPlayer player, int count) => player.QueueDiscardTriggers(count, own: true);
    /// <summary>Causes each eligible opponent to discard the requested number of cards.</summary>
    void DiscardFromOpponents(int count) { }
    /// <summary>Choose a legal player for an ability that can deal damage to any target.</summary>
    int? ChooseDamageTarget();
    /// <summary>Resolve targeted damage and life gain together if the chosen player remains legal.</summary>
    void DealDamageAndGainLife(int target, int damage, int gain);

    /// <summary>Applies a life total change and optionally checks whether it eliminates the player.</summary>
    void ChangeLife(double amount, bool checkForLoss);
    /// <summary>Applies self-inflicted damage and checks for a resulting loss.</summary>
    void DamageSelf(int amount) => ChangeLife(-amount, checkForLoss: true);
    /// <summary>Makes eligible opponents lose life, using a single target when the effect requires one.</summary>
    int? DrainOpponents(bool singleTarget, int amount, int? casterPosition);
    /// <summary>Gives poison counters to eligible living opponents, optionally requiring existing poison.</summary>
    void PoisonOpponents(int amount, bool alreadyPoisoned = false);
    /// <summary>Settles the consequences of newly placed poison counters at the appropriate resolution point.</summary>
    void ResolvePoisonOutcome();
    /// <summary>Declares eligible attackers and resolves their combat against the game opponents.</summary>
    void Attack(GoldfishPlayer.Permanent[] attackers);
    /// <summary>Determines whether the creature can currently deal lethal combat damage.</summary>
    bool WouldAttackForLethal(GoldfishPlayer.Permanent permanent, int power);
    /// <summary>Offers legal counters when the pending spell has no selected interaction target.</summary>
    bool AnswerSpell(GoldfishCard spell, bool commander);
    /// <summary>Offers legal counters and protection for the pending spell's chosen target.</summary>
    bool AnswerSpell(GoldfishCard spell, bool commander, TableRemoval.Target target) => AnswerSpell(spell, commander);
    /// <summary>Indicates whether this game needs to check continuous casting restrictions.</summary>
    bool ChecksCastingRestrictions => false;
    /// <summary>Checks whether the seat may cast this spell from the indicated zone.</summary>
    bool MayCastSpell(GoldfishCard spell, bool fromHand, GoldfishCastingRestrictions.Projection earlier = default,
        ReadOnlySpan<int> resolved = default) => true;
    /// <summary>Reports a completed casting action to the game before the spell resolves.</summary>
    void SpellCast() { }
    /// <summary>Reports completed draws to any opposing abilities that care about them.</summary>
    void CardsDrawn(int count) { }
    /// <summary>Provides a scope that defers cast-related reactions until the cast action is settled.</summary>
    GoldfishTriggerQueue.CastScope DeferCastTriggers() => default;
    /// <summary>Attempts to pay for, resolve, and retain the pieces needed by a supported combo.</summary>
    bool ResolveComboPieces(ReadOnlySpan<int> pending, List<GoldfishPlayer.Permanent>? boardPieces, ReadOnlySpan<int> tapPieces);
    /// <summary>Records a win from a proven combo finish.</summary>
    void WinByCombo();
    /// <summary>Applies the supported sweeper effect from a resolved spell.</summary>
    void ResolveSweep(GoldfishCard card);
    /// <summary>Selects a legal target or mode for an interaction spell.</summary>
    bool ChooseInteraction(GoldfishCard card, ref TableRemoval.Target target, bool paidSweep = false);
    /// <summary>Finds a legal cast of Cyclonic Rift using its overload cost.</summary>
    TableRemoval.Target FindOverload(GoldfishCard card) => default;
    /// <summary>Indicates whether this game driver can model the card's interaction.</summary>
    bool SupportsInteraction(GoldfishCard card);
    /// <summary>Checks whether the current board and game phase allow this card to be played.</summary>
    bool CanPlay(GoldfishCard card);
    /// <summary>Scores the card's available interaction for the pilot's cast decision.</summary>
    int? InteractionScore(GoldfishCard card);
    /// <summary>Checks whether the card is a useful answer to leave mana available for.</summary>
    bool CanReserveFor(GoldfishCard card, int amount, int available);
    // Each call enters a new phase or step and empties every mana pool.
    /// <summary>Updates whether the player is in an eligible main phase.</summary>
    void SetMainPhase(bool active);
    /// <summary>Lets the game respond after the player completes the turn draw.</summary>
    void AfterDraw();
    /// <summary>Records that a commander left the battlefield.</summary>
    void RecordCommanderRemoval();
}
