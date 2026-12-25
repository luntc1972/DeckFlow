namespace DeckFlow.Core.Goldfish;

internal interface IGoldfishDriver
{
    int Turn { get; }
    double Life { get; }
    bool Finished { get; }
    bool ShouldHoldAnswers { get; }
    bool CanSweep { get; }
    bool CanAttemptCombos { get; }

    void EmptyLibrary();

    void ChangeLife(double amount, bool checkForLoss);
    int? DrainOpponents(bool singleTarget, int amount);
    void ProliferatePoison();
    void Attack(GoldfishPlayer.Permanent[] attackers);
    bool WouldAttackForLethal(GoldfishPlayer.Permanent permanent, int power);
    bool AnswerSpell(GoldfishCard spell, bool commander);
    bool ResolveComboPieces(ReadOnlySpan<int> pending, List<GoldfishPlayer.Permanent>? boardPieces, ReadOnlySpan<int> tapPieces);
    void WinByCombo();
    void SweepBattlefield();
    void RecordCommanderRemoval();
}
