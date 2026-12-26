namespace DeckFlow.Core.Goldfish;

internal enum GoldfishThreat { AfterWipe, AfterRemoval, AfterCounterspell, RivalAboutToWin, Normal }

internal sealed class GoldfishSituation
{
    private int _ownTurns;
    private int _endedTurn;
    private int _wipeUntil;
    private int _removalUntil;
    private int _counterUntil;

    internal void StartTurn() => _ownTurns++;

    internal void EndTurn() => _endedTurn = _ownTurns;

    internal void Wiped() => _wipeUntil = _ownTurns + 2;

    internal void Removed() => _removalUntil = _ownTurns + 1;

    internal void Countered() => _counterUntil = _ownTurns + 1;

    internal GoldfishThreat Current(bool rivalAboutToWin)
    {
        if (_wipeUntil > _endedTurn)
        {
            return GoldfishThreat.AfterWipe;
        }

        if (_removalUntil > _endedTurn)
        {
            return GoldfishThreat.AfterRemoval;
        }

        if (_counterUntil > _endedTurn)
        {
            return GoldfishThreat.AfterCounterspell;
        }

        return rivalAboutToWin ? GoldfishThreat.RivalAboutToWin : GoldfishThreat.Normal;
    }
}
