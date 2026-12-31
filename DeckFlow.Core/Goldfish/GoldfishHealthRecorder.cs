using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

using static DeckFlow.Core.Goldfish.GoldfishHealth;

namespace DeckFlow.Core.Goldfish;

/// <summary>Collects per-turn diagnostic measurements without changing the simulation policy.</summary>
internal sealed class GoldfishHealthRecorder(GoldfishDeck deck)
{
    private const int FirstCountedTurn = 4;
    private const int LastReportedTurn = 12;
    private const int MissingPiecesTurn = 10;

    private readonly GoldfishHealthCombos _combos = new(deck.Facts);
    private readonly Cost[] _relaxedCosts = deck.Facts.Cards.Select(RelaxColors).ToArray();
    private readonly TurnTally[] _turns = Enumerable.Range(0, LastReportedTurn + 1).Select(_ => new TurnTally()).ToArray();
    private readonly HashSet<string> _turnColorCards = new(StringComparer.Ordinal);
    private readonly HashSet<string> _gameColorCards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _colorCards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _missingPieces = new(StringComparer.Ordinal);
    private readonly List<int> _firstTopdeckTurns = [];
    private int _games, _eligible, _low, _repeatedLow, _color, _colorOnly, _flood, _repeatedFlood, _topdeckTurns, _missingGames;
    private int _seen, _lastStarted, _lowTurns, _floodTurns, _gameTopdeckTurns, _firstTopdeck, _unspent;
    private bool _eligibleGame, _lowThisTurn, _topdeckThisTurn, _floodThisTurn;

    /// <summary>Executes the requested diagnostic simulations and combines their measurements.</summary>
    internal static (GoldfishHealth Health, GoldfishWipeResult Wipe) Run(GoldfishDeck deck, GoldfishOptions options, CancellationToken cancellationToken)
    {
        var recorder = new GoldfishHealthRecorder(deck);
        var wipes = new GoldfishWipeTally();
        for (int i = 0; i < options.Games; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GoldfishWipeTally.Play(deck, null, options.Seed, options.FirstGame + i, null, wipes, health: recorder);
        }

        return (recorder.Report(), wipes.Report(null));
    }

    /// <summary>Resets per-game diagnostic state and records the starting configuration.</summary>
    internal void Open(GoldfishPlayer player, ReadOnlySpan<int> library)
    {
        _seen = player.Hand.Count;
        _lastStarted = _lowTurns = _floodTurns = _gameTopdeckTurns = _firstTopdeck = 0;
        _eligibleGame = false;
        _gameColorCards.Clear();
        _combos.Open(player, library);
    }

    /// <summary>Records that the current game exposed another card.</summary>
    internal void SeeCard() => _seen++;

    /// <summary>Initializes the diagnostic tally for a new turn.</summary>
    internal void StartTurn(int turn) => _lastStarted = turn;

    /// <summary>Measures currently available mana and casting opportunities after the first land play.</summary>
    internal void AfterFirstLand(GoldfishPlayer player)
    {
        _lowThisTurn = false;
        _turnColorCards.Clear();
        if (player.Driver.Finished)
        {
            return;
        }

        int available = player.Mana.Available;
        foreach (int id in player.Hand)
        {
            Probe(id);
        }

        for (int id = 0; id < player.CommanderCount; id++)
        {
            if (!player.CommanderInPlay[id])
            {
                Probe(id);
            }
        }

        // Probe the same position under the selected mana conditions.
        void Probe(int id)
        {
            GoldfishCard card = player.Card(id);
            if (!GoldfishPolicy.IsCastable(player, card))
            {
                return;
            }

            Cost cost = player.CostToPay(id, out int tax);
            int lifeLoss = GoldfishCastForecast.LifeLoss(player, id);
            Cost printedRelaxed = _relaxedCosts[id];
            bool hasColors = printedRelaxed.Symbols.Count != card.CastingCost.Symbols.Count;
            Cost relaxed = !hasColors ? cost : cost.Generic == card.CastingCost.Generic ? printedRelaxed
                : printedRelaxed with { Generic = printedRelaxed.Generic - card.CastingCost.Generic + cost.Generic };
            if (!player.Mana.Pay(relaxed, tax, spend: false, effectLife: lifeLoss, convoke: card.HasConvoke, allowReadyConvoke: true))
            {
                _lowThisTurn |= available <= 3 && GoldfishPlayer.ManaNeeded(cost, tax) > available;
            }
            else if (hasColors
                && !player.Mana.Pay(cost, tax, spend: false, effectLife: lifeLoss, convoke: card.HasConvoke, allowReadyConvoke: true))
            {
                _turnColorCards.Add(card.Name);
            }
        }
    }

    /// <summary>Captures hand state before the cleanup discard.</summary>
    internal void BeforeDiscard(GoldfishPlayer player)
    {
        if (player.Driver.Finished)
        {
            return;
        }

        _unspent = player.Mana.Available;
        _topdeckThisTurn = player.Hand.Count <= 1;
        _floodThisTurn = _unspent >= 3 && player.Hand.All(id =>
            player.Card(id).IsLand || player.Card(id).HasLandFace || player.Card(id).RitualMana.Amount > 0);
    }

    /// <summary>Records the result of cleanup discard in the current turn's diagnostics.</summary>
    internal void AfterDiscard(GoldfishPlayer player)
    {
        if (player.Driver.Finished)
        {
            return;
        }

        int turn = player.Driver.Turn;
        bool color = _turnColorCards.Count > 0;
        if (turn <= LastReportedTurn)
        {
            _turns[turn].Add(_lowThisTurn, color, _floodThisTurn, _topdeckThisTurn, _unspent, _seen);
        }

        if (turn >= FirstCountedTurn)
        {
            _eligibleGame = true;
            _lowTurns += _lowThisTurn ? 1 : 0;
            _floodTurns += _floodThisTurn ? 1 : 0;
            _gameColorCards.UnionWith(_turnColorCards);
            if (_topdeckThisTurn && _gameTopdeckTurns++ == 0)
            {
                _firstTopdeck = turn;
            }
        }

        var missing = _combos.Record(player, turn == MissingPiecesTurn);
        if (missing.Count > 0)
        {
            _missingGames++;
            foreach (string name in missing)
            {
                Increment(_missingPieces, name);
            }
        }
    }

    /// <summary>Finalizes diagnostic counts and records the game result.</summary>
    internal void EndGame(int turn, Outcome result)
    {
        _games++;
        _combos.Finish(turn, result, _lastStarted);
        if (!_eligibleGame)
        {
            return;
        }

        _eligible++;
        _low += _lowTurns > 0 ? 1 : 0;
        _repeatedLow += _lowTurns >= 2 ? 1 : 0;
        _flood += _floodTurns > 0 ? 1 : 0;
        _repeatedFlood += _floodTurns >= 2 ? 1 : 0;
        if (_gameColorCards.Count > 0)
        {
            _color++;
            _colorOnly += _lowTurns == 0 ? 1 : 0;
            foreach (string name in _gameColorCards)
            {
                Increment(_colorCards, name);
            }
        }

        if (_gameTopdeckTurns > 0)
        {
            _firstTopdeckTurns.Add(_firstTopdeck);
            _topdeckTurns += _gameTopdeckTurns;
        }
    }

    /// <summary>Builds the diagnostic report from accumulated game and turn data.</summary>
    internal GoldfishHealth Report()
    {
        var rows = new GoldfishHealthTurn[LastReportedTurn];
        for (int turn = 1; turn <= rows.Length; turn++)
        {
            var row = _turns[turn];
            rows[turn - 1] = new(turn, row.Games, Share(row.Low, row.Games), Share(row.Color, row.Games),
                Share(row.Flood, row.Games), Share(row.Topdeck, row.Games), Share(row.Unspent, row.Games),
                Share(row.Seen, row.Games), _combos.AssembledShare(turn, _games), _combos.DrawsShare(turn, _games));
        }

        _firstTopdeckTurns.Sort();
        int count = _firstTopdeckTurns.Count;
        double? median = count == 0 ? null : (_firstTopdeckTurns[(count - 1) / 2] + _firstTopdeckTurns[count / 2]) / 2.0;
        return new(_games, FirstCountedTurn, _eligible, Array.AsReadOnly(rows), Share(_low, _eligible),
            Share(_repeatedLow, _eligible), Share(_color, _eligible), Share(_colorOnly, _eligible), Share(_flood, _eligible),
            Share(_repeatedFlood, _eligible), Share(count, _eligible), median, Share(_topdeckTurns, count),
            TopCards(_colorCards, _eligible), TopCards(_missingPieces, _missingGames), _missingGames, _combos.Supported);
    }

    /// <summary>Creates a cost that removes its color requirements for a comparison probe.</summary>
    private static Cost RelaxColors(GoldfishCard card)
    {
        Cost cost = card.CastingCost;
        Symbol[] colorless = cost.Symbols.Where(symbol => (symbol.Colors & ~ManaColor.Colorless) == ManaColor.None).ToArray();
        int colored = cost.Symbols.Count - colorless.Length;
        return colored == 0 ? cost : cost with { Generic = cost.Generic + colored, Symbols = colorless };
    }

    /// <summary>Increments the diagnostic count corresponding to the given key.</summary>
    private static void Increment(Dictionary<string, int> counts, string name) =>
        counts[name] = counts.GetValueOrDefault(name) + 1;

    /// <summary>Returns the cards contributing most often to the measured diagnostic outcome.</summary>
    private static IReadOnlyList<GoldfishNamedShare> TopCards(Dictionary<string, int> counts, int games) =>
        Array.AsReadOnly(counts.OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key, StringComparer.Ordinal)
            .Take(5).Select(entry => new GoldfishNamedShare(entry.Key, (double)entry.Value / games)).ToArray());

    /// <summary>Accumulates diagnostics observed on one numbered turn.</summary>
    private sealed class TurnTally
    {
        internal int Games, Low, Color, Flood, Topdeck, Unspent, Seen;

        /// <summary>Combines the measurements from another tally into this turn's totals.</summary>
        internal void Add(bool low, bool color, bool flood, bool topdeck, int unspent, int seen)
        {
            Games++;
            Low += low ? 1 : 0;
            Color += color ? 1 : 0;
            Flood += flood ? 1 : 0;
            Topdeck += topdeck ? 1 : 0;
            Unspent += unspent;
            Seen += seen;
        }
    }
}
