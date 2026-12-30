namespace DeckFlow.Core.Goldfish;

internal enum GoldfishThreat { AfterWipe, AfterRemoval, AfterCounterspell, RivalAboutToWin, Normal }

/// <summary>Tracks turn boundaries and interruptions relevant to pilot decisions.</summary>
internal sealed class GoldfishSituation
{
    private int _ownTurns;
    private int _endedTurn;
    private int _wipeUntil;
    private int _removalUntil;
    private int _counterUntil;

    /// <summary>Records the state at the start of the pilot’s turn.</summary>
    internal void StartTurn() => _ownTurns++;

    /// <summary>Closes the turn’s observations after the pilot finishes playing.</summary>
    internal void EndTurn() => _endedTurn = _ownTurns;

    /// <summary>Records a board wipe for subsequent play decisions.</summary>
    internal void Wiped() => _wipeUntil = _ownTurns + 2;

    /// <summary>Records a permanent lost to removal.</summary>
    internal void Removed() => _removalUntil = _ownTurns + 1;

    /// <summary>Records a spell stopped by a counterspell.</summary>
    internal void Countered() => _counterUntil = _ownTurns + 1;

    /// <summary>Builds the current situation from the tracked game events.</summary>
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
