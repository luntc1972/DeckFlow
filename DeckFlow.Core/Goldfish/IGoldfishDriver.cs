namespace DeckFlow.Core.Goldfish;

internal interface IGoldfishDriver
{
    int Turn { get; }
    int OwnTurns { get; }
    int LivingOpponents { get; }
    double Life { get; }
    bool Finished { get; }
    bool ShouldHoldAnswers { get; }
    bool CanAttemptCombos { get; }
    bool RequiresCastProgress { get; }
    bool KeepsReserveUntapped { get; }

    void EmptyLibrary();
    void MillAltarOpponents(int count) { }

    void CardsDiscarded(GoldfishPlayer player, int count) => player.QueueDiscardTriggers(count, own: true);
    void DiscardFromOpponents(int count) { }
    int? DiscardDamageTarget() => null;

    void ChangeLife(double amount, bool checkForLoss);
    void DamageSelf(int amount) => ChangeLife(-amount, checkForLoss: true);
    int? DrainOpponents(bool singleTarget, int amount, int? casterPosition);
    void PoisonOpponents(int amount, bool alreadyPoisoned = false);
    void ResolvePoisonOutcome();
    void Attack(GoldfishPlayer.Permanent[] attackers);
    bool WouldAttackForLethal(GoldfishPlayer.Permanent permanent, int power);
    bool AnswerSpell(GoldfishCard spell, bool commander);
    bool AnswerSpell(GoldfishCard spell, bool commander, TableRemoval.Target target) => AnswerSpell(spell, commander);
    /// <summary>Indicates whether this game needs to check continuous casting restrictions.</summary>
    bool ChecksCastingRestrictions => false;
    /// <summary>Checks whether the seat may cast this spell from the indicated zone.</summary>
    bool MayCastSpell(GoldfishCard spell, bool fromHand) => true;
    void SpellCast() { }
    void CardsDrawn(int count) { }
    GoldfishTriggerQueue.CastScope DeferCastTriggers() => default;
    bool ResolveComboPieces(ReadOnlySpan<int> pending, List<GoldfishPlayer.Permanent>? boardPieces, ReadOnlySpan<int> tapPieces);
    void WinByCombo();
    void ResolveSweep(GoldfishCard card);
    bool ChooseInteraction(GoldfishCard card, ref TableRemoval.Target target, bool paidSweep = false);
    TableRemoval.Target FindOverload(GoldfishCard card) => default;
    bool SupportsInteraction(GoldfishCard card);
    bool CanPlay(GoldfishCard card);
    int? InteractionScore(GoldfishCard card);
    bool CanReserveFor(GoldfishCard card, int amount, int available);
    // Each call enters a new phase or step and empties every mana pool.
    void SetMainPhase(bool active);
    void AfterDraw();
    void RecordCommanderRemoval();
}
