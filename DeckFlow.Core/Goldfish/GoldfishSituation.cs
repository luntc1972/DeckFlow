namespace DeckFlow.Core.Goldfish;

internal enum GoldfishThreat { AfterWipe, AfterRemoval, AfterCounterspell, RivalAboutToWin, Normal }

internal sealed class GoldfishSituation
{
    private int _ownTurns;
    private int _wipeUntil;
    private int _removalUntil;
    private int _counterUntil;

    internal void StartTurn() => _ownTurns++;

    internal void EndTurn()
    {
        if (_wipeUntil == _ownTurns)
        {
            _wipeUntil = 0;
        }

        if (_removalUntil == _ownTurns)
        {
            _removalUntil = 0;
        }

        if (_counterUntil == _ownTurns)
        {
            _counterUntil = 0;
        }
    }

    internal void Wiped() => _wipeUntil = _ownTurns + 2;

    internal void Removed() => _removalUntil = _ownTurns + 1;

    internal void Countered() => _counterUntil = _ownTurns + 1;

    internal GoldfishThreat Current(bool rivalAboutToWin)
    {
        if (_wipeUntil > 0)
        {
            return GoldfishThreat.AfterWipe;
        }

        if (_removalUntil > 0)
        {
            return GoldfishThreat.AfterRemoval;
        }

        if (_counterUntil > 0)
        {
            return GoldfishThreat.AfterCounterspell;
        }

        return rivalAboutToWin ? GoldfishThreat.RivalAboutToWin : GoldfishThreat.Normal;
    }
}
