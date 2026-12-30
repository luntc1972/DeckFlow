using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

/// <summary>Records when indexed combo pieces are drawn or assembled in a simulation.</summary>
internal sealed class GoldfishHealthCombos(GoldfishDeckFacts facts)
{
    private readonly Piece[][] _attempts = facts.ComboAttempts.Select(attempt => attempt.CardNames
        .Select(name => new Piece(name, Enumerable.Range(0, facts.Cards.Count)
            .Where(id => StringComparer.OrdinalIgnoreCase.Equals(name, facts.Cards[id].Name)).ToArray()))
        .ToArray()).ToArray();
    private readonly int[] _drawTurns = new int[facts.Cards.Count];
    private readonly bool[] _present = new bool[facts.Cards.Count];
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    private readonly int[] _assembled = new int[PodRules.TurnLimit + 1];
    private readonly int[] _drawn = new int[PodRules.TurnLimit + 1];
    private int _assembledTurn;
    private int _drawTurn;

    internal bool Supported => _attempts.Length > 0;

    /// <summary>Initializes combo tracking for a game and indexes the pieces in its starting library.</summary>
    internal void Open(GoldfishPlayer player, ReadOnlySpan<int> library)
    {
        _assembledTurn = 0;
        _drawTurn = int.MaxValue;
        if (!Supported)
        {
            return;
        }

        for (int i = 0; i < library.Length; i++)
        {
            _drawTurns[library[i]] = library.Length - i;
        }

        Array.Clear(_drawTurns, 0, player.CommanderCount);
        foreach (int id in player.Hand)
        {
            _drawTurns[id] = 0;
        }

        foreach (var attempt in _attempts)
        {
            int lastPiece = 0;
            foreach (var piece in attempt)
            {
                int draw = int.MaxValue;
                foreach (int id in piece.Ids)
                {
                    draw = Math.Min(draw, _drawTurns[id]);
                }

                lastPiece = Math.Max(lastPiece, draw);
            }

            _drawTurn = Math.Min(_drawTurn, Math.Max(1, lastPiece));
        }
    }

    /// <summary>Checks current combo progress and records missing pieces when requested.</summary>
    internal IReadOnlyCollection<string> Record(GoldfishPlayer player, bool countMissing)
    {
        _missing.Clear();
        if (!Supported || _assembledTurn != 0)
        {
            return _missing;
        }

        Array.Clear(_present);
        Array.Fill(_present, true, 0, player.CommanderCount);
        foreach (int id in player.Hand)
        {
            _present[id] = true;
        }

        foreach (var permanent in player.Board)
        {
            if (permanent.Id >= 0)
            {
                _present[permanent.Id] = true;
            }
        }

        foreach (var attempt in _attempts)
        {
            string? missing = null;
            int count = 0;
            foreach (var piece in attempt)
            {
                if (!piece.Ids.Any(id => _present[id]))
                {
                    missing = piece.Name;
                    count++;
                }
            }

            if (count == 0)
            {
                _assembledTurn = player.Driver.Turn;
                _missing.Clear();
                break;
            }

            if (countMissing && count == 1 && missing is not null)
            {
                _missing.Add(missing);
            }
        }

        return _missing;
    }

    /// <summary>Finalizes combo observations through the recorded game endpoint.</summary>
    internal void Finish(int turn, Outcome result, int lastStarted)
    {
        int assembled = _assembledTurn == 0 && result == Outcome.Combo ? turn : _assembledTurn;
        if (assembled > 0)
        {
            _assembled[assembled]++;
        }

        if (_drawTurn <= lastStarted)
        {
            _drawn[_drawTurn]++;
        }
    }

    /// <summary>Returns the measured share of games with an assembled combo by the requested turn.</summary>
    internal double? AssembledShare(int turn, int games) => Share(_assembled, turn, games);

    /// <summary>Returns the measured share of games with combo pieces drawn by the requested turn.</summary>
    internal double? DrawsShare(int turn, int games) => Share(_drawn, turn, games);

    /// <summary>Converts the cumulative observation count into a share of the sampled games.</summary>
    private double? Share(int[] counts, int turn, int games)
    {
        if (!Supported)
        {
            return null;
        }

        int total = 0;
        for (int i = 1; i <= turn; i++)
        {
            total += counts[i];
        }

        return GoldfishHealth.Share(total, games);
    }

    /// <summary>Identifies an indexed combo piece and the deck slots that can fill it.</summary>
    private sealed record Piece(string Name, int[] Ids);
}
