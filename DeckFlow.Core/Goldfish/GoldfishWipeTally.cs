using static DeckFlow.Core.Goldfish.GoldfishHealth;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

/// <summary>Aggregates the results of games used to measure wipe recovery.</summary>
internal sealed class GoldfishWipeTally
{
    private readonly int[] _recoveryTurns = new int[PodRules.TurnLimit + 1];
    private int _games;
    private int _noCreatures;
    private int _stopped;
    private int _destroyed;
    private int _cards;
    private int _originalWins;
    private int _twinWins;
    private int _lostCreatures;
    private int _regained;
    private int _wonWithoutRegaining;

    /// <summary>Identifies the turn selected for the wipe experiment.</summary>
    internal static int WipeTurn(int game) => 5 + game % 3;

    /// <summary>Runs the wipe experiment for one game.</summary>
    internal static void Play(GoldfishDeck deck, PodProfile? profile, int seed, int game,
        GoldfishStatistics? statistics, GoldfishWipeTally? tally, int delay = 0,
        IReadOnlyList<PodProfile>? lineup = null, GoldfishHealthRecorder? health = null)
    {
        int turn = WipeTurn(game);
        var probe = tally is null ? null : new GoldfishWipeProbe(turn);
        var original = new GoldfishGame(deck, profile, seed, game, statistics, rivalDelay: delay,
            lineup: lineup, health: health, playLeftovers: health is not null, wipeProbe: probe);
        original.Play();
        if (tally is null || probe is not { HitCheckpoint: true })
        {
            return;
        }

        if (probe.NoCreatures)
        {
            tally.Add(original.Result, original.Result, probe);
            return;
        }

        var forced = new GoldfishWipeProbe(turn, forceWipe: true);
        var twin = new GoldfishGame(deck, profile, seed, game, null, rivalDelay: delay,
            lineup: lineup, playLeftovers: health is not null, wipeProbe: forced);
        twin.Play();
        tally.Add(original.Result, twin.Result, forced);
    }

    /// <summary>Records the recovery result for one trial.</summary>
    internal void Add(Outcome original, Outcome twin, GoldfishWipeProbe probe) =>
        Add(probe.NoCreatures, probe.StoppedWipe, probe.CreaturesDestroyed, probe.HandAfterWipe,
            IsWin(original), IsWin(twin), probe.TurnsToRegainPower);

    /// <summary>Updates the recovery counts and distributions from the measured wipe outcome.</summary>
    internal void Add(bool noCreatures, bool stopped, int destroyed, int cards,
        bool originalWon, bool twinWon, int? turnsToRegain)
    {
        _games++;
        _noCreatures += noCreatures ? 1 : 0;
        _stopped += stopped ? 1 : 0;
        _destroyed += destroyed;
        _cards += cards;
        _originalWins += originalWon ? 1 : 0;
        _twinWins += twinWon ? 1 : 0;

        if (destroyed == 0)
        {
            return;
        }

        _lostCreatures++;
        if (turnsToRegain is int turns)
        {
            _regained++;
            _recoveryTurns[turns]++;
        }
        else if (twinWon)
        {
            _wonWithoutRegaining++;
        }
    }

    /// <summary>Builds the wipe recovery summary for the report.</summary>
    internal GoldfishWipeResult Report(int? bracket) =>
        new(bracket, _games, Share(_noCreatures, _games), Share(_stopped, _games - _noCreatures),
            Share(_destroyed, _games), Share(_cards, _games), Share(_originalWins, _games),
            Share(_twinWins, _games), Share(_regained, _lostCreatures), MedianRecovery(),
            Share(_wonWithoutRegaining, _lostCreatures));

    /// <summary>Finds the middle recovery time among the recorded trials.</summary>
    private int? MedianRecovery()
    {
        int halfway = (_lostCreatures + 1) / 2;
        if (halfway == 0 || _regained < halfway)
        {
            return null;
        }

        int recovered = 0;
        for (int turn = 1; turn < _recoveryTurns.Length; turn++)
        {
            recovered += _recoveryTurns[turn];
            if (recovered >= halfway)
            {
                return turn;
            }
        }

        return null;
    }
}
