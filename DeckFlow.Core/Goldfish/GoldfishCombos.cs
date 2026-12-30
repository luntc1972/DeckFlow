using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishCombos(GoldfishPlayer player, IReadOnlyList<GoldfishCombos.Attempt> attempts)
{
    internal sealed record Attempt(GoldfishCombo Combo, IReadOnlyList<string> CardNames, string? Payoff, int MinimumCharge,
        bool UsesArtifactEngine = false, bool UsesBillLonis = false, bool UsesTookVending = false);

    private readonly IReadOnlyList<Attempt> _attempts = attempts;
    private int _lastAttempt;
    private readonly List<Symbol> _symbols = new(12);

    internal static IReadOnlyList<Attempt> BuildAttempts(IReadOnlyList<GoldfishCard> cards, IReadOnlyList<GoldfishCombo> combos)
    {
        var attempts = new List<Attempt>();
        foreach (GoldfishCombo combo in combos)
        {
            int pieceCount = combo.CardNames.Count;
            if (pieceCount is 0 or > 4 || TableGame.IsBillLonisLoop(combo) || TableGame.IsTookVendingLoop(combo)
                || TableGame.IsVendingExtruderLoop(combo))
            {
                continue;
            }

            if (combo.Results.HasFlag(GoldfishComboResult.Win))
            {
                attempts.Add(new Attempt(combo, combo.CardNames, null, 0));
                continue;
            }

            foreach (var (name, charge) in combo.Payoffs(cards))
            {
                IReadOnlyList<string> names = combo.CardNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                    ? combo.CardNames : [.. combo.CardNames, name];
                attempts.Add(new Attempt(combo, names, name, charge));
            }
        }

        return attempts.AsReadOnly();
    }

    internal static IReadOnlyList<Attempt> AddTableAttempts(IReadOnlyList<Attempt> attempts, IReadOnlyList<GoldfishCard> cards,
        IReadOnlyList<GoldfishCombo> combos)
    {
        List<Attempt>? tableAttempts = null;
        foreach (GoldfishCombo combo in combos)
        {
            foreach (string payoff in TableGame.BillLonisPayoffs(combo, cards))
            {
                tableAttempts ??= new List<Attempt>(attempts);
                tableAttempts.Add(new Attempt(combo, [.. combo.CardNames, payoff], payoff, 0, UsesBillLonis: true));
            }

            foreach (string payoff in TableGame.ArtifactEnginePayoffs(combo, cards))
            {
                tableAttempts ??= new List<Attempt>(attempts);
                tableAttempts.Add(new Attempt(combo, [.. combo.CardNames, payoff], payoff, 0, UsesArtifactEngine: true));
            }

            foreach (string payoff in TableGame.TookVendingPayoffs(combo, cards))
            {
                tableAttempts ??= new List<Attempt>(attempts);
                IReadOnlyList<string> pieces = payoff == "Walking Ballista"
                    ? [.. combo.CardNames, "Rosie Cotton of South Lane", payoff]
                    : [.. combo.CardNames, payoff];
                tableAttempts.Add(new Attempt(combo, pieces, payoff, 0, UsesTookVending: true));
            }
        }

        return tableAttempts?.AsReadOnly() ?? attempts;
    }

    internal bool IsPiece(string name)
    {
        foreach (Attempt combo in _attempts)
        {
            foreach (string piece in combo.CardNames)
            {
                if (Matches(piece, name))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal int MissingFor(string name)
    {
        int best = int.MaxValue;
        if (!IsPiece(name) || Find(name, out _) >= 0)
        {
            return best;
        }

        foreach (Attempt combo in _attempts)
        {
            int missing = 0;
            bool contains = false;
            foreach (string piece in combo.CardNames)
            {
                contains |= Matches(piece, name);
                if (Find(piece, out _) < 0)
                {
                    missing++;
                }
            }

            if (contains && (combo.CardNames.Count == combo.Combo.CardNames.Count || !Matches(name, combo.Payoff)
                || !_attempts.Any(alternative => ReferenceEquals(alternative.Combo, combo.Combo)
                    && alternative.Payoff is string other && Find(other, out _) >= 0)))
            {
                best = Math.Min(best, missing);
            }
        }

        return best;
    }

    internal bool HasNearCombo()
    {
        foreach (Attempt attempt in _attempts)
        {
            int missing = 0;
            bool hasBoardPiece = false;
            foreach (string piece in attempt.CardNames)
            {
                missing += Find(piece, out var permanent) < 0 ? 1 : 0;
                hasBoardPiece |= permanent is not null;
            }

            if (missing == 1 && hasBoardPiece)
            {
                return true;
            }
        }

        return false;
    }

    internal bool TryWin(bool boardOnly = false)
    {
        if (_lastAttempt == player.Driver.Turn)
        {
            return false;
        }

        if (player.Driver is TableGame.Seat seat && (seat.TryWalkingBallistaFinish() || seat.TryRepeatableUntapFinish()))
        {
            _lastAttempt = player.Driver.Turn;
            return true;
        }

        if (_attempts.Count == 0)
        {
            return false;
        }

        Span<int> pending = stackalloc int[5];
        Span<int> pieces = stackalloc int[5];
        Span<int> tapPieces = stackalloc int[5];
        List<GoldfishPlayer.Permanent>? boardPieces = null;
        foreach (Attempt combo in _attempts)
        {
            if (combo.UsesBillLonis)
            {
                if (player.Driver is TableGame.Seat pilot && pilot.TryBillLonisPayoff(combo.Combo, combo.Payoff!))
                {
                    _lastAttempt = player.Driver.Turn;
                    return true;
                }

                continue;
            }

            if (combo.UsesTookVending)
            {
                if (player.Driver is TableGame.Seat pilot && pilot.TryTookVendingPayoff(combo.Payoff!))
                {
                    _lastAttempt = player.Driver.Turn;
                    return true;
                }

                continue;
            }

            if (combo.UsesArtifactEngine)
            {
                if (player.Driver is TableGame.Seat pilot && pilot.TryArtifactEnginePayoff(combo.Combo, combo.Payoff!))
                {
                    _lastAttempt = player.Driver.Turn;
                    return true;
                }

                continue;
            }

            int pieceCount = 0;
            int handPieces = 0;
            int tapCount = 0;
            int generic = 0;
            int life = 0;
            bool ready = true;
            boardPieces?.Clear();
            _symbols.Clear();
            foreach (string piece in combo.CardNames)
            {
                bool listedPiece = pieceCount < combo.Combo.CardNames.Count;
                int minimumCharge = Matches(piece, combo.Payoff) ? combo.MinimumCharge : 0;
                int id = Find(piece, out var permanent, pieces[..pieceCount], minimumCharge);
                if (id < 0)
                {
                    ready = false;
                    break;
                }

                pieces[pieceCount++] = id;
                GoldfishCard card = player.Card(id);
                if (permanent is not null)
                {
                    if (listedPiece && permanent.Creature && card.HasTapAbility)
                    {
                        if (!player.Ready(permanent) || permanent.Tapped)
                        {
                            ready = false;
                            break;
                        }

                        tapPieces[tapCount++] = id;
                    }

                    (boardPieces ??= new()).Add(permanent);
                    continue;
                }

                Cost pieceCost = player.CostToPay(id, out int tax);
                if (!pieceCost.IsPayable || card.IsLand
                    || (listedPiece && card.IsCreature && card.HasTapAbility && !card.HasHaste)
                    || (minimumCharge > 0 && EntryCharge(card, pending[..handPieces]) < minimumCharge))
                {
                    ready = false;
                    break;
                }

                generic += pieceCost.Generic + tax;
                life += pieceCost.Life;
                _symbols.AddRange(pieceCost.Symbols);
                pending[handPieces++] = id;
            }

            if (!ready || (boardOnly && handPieces > 0))
            {
                continue;
            }

            var cost = new Cost
            {
                Generic = generic,
                Symbols = _symbols,
                Life = life,
            };
            bool table = player.Driver is TableGame.Seat;
            if (!player.Mana.Pay(cost, spend: !table, unavailable: tapPieces[..tapCount]))
            {
                var rituals = player.Mana.PlanRituals(cost, unavailable: tapPieces[..tapCount],
                    pending: pending[..handPieces]);
                if (rituals is null)
                {
                    if (player.Mana.CanPayAfterSkirge(cost, unavailable: tapPieces[..tapCount], pending: pending[..handPieces])
                        && player.Mana.TryActivateSkirge(pending: pending[..handPieces]))
                    {
                        return true;
                    }

                    continue;
                }

                player.Mana.CastRituals(rituals, tapPieces[..tapCount]);
                return true;
            }

            if (player.Driver is TableGame.Seat reportSeat)
            {
                reportSeat.FirstCatalogComboAttemptTurn ??= reportSeat.OwnTurns;
            }

            _lastAttempt = player.Driver.Turn;
            if (!table)
            {
                foreach (int id in pending[..handPieces])
                {
                    player.TakeFromOrigin(id);
                }
            }

            if (player.Driver.ResolveComboPieces(pending[..handPieces], boardPieces, tapPieces[..tapCount])
                && !player.Driver.Finished)
            {
                if (combo.MinimumCharge > 0)
                {
                    Find(combo.Payoff!, out var chargedPayoff, minimumCharge: combo.MinimumCharge);
                    if (chargedPayoff is null)
                    {
                        return true;
                    }
                }

                player.Driver.WinByCombo();
            }

            return true;
        }

        return false;
    }

    private int Find(string name, out GoldfishPlayer.Permanent? permanent, ReadOnlySpan<int> excluded = default, int minimumCharge = 0)
    {
        permanent = null;
        int best = -1;
        foreach (var candidate in player.Board)
        {
            if (candidate.Charge >= minimumCharge && candidate.Id >= 0 && !excluded.Contains(candidate.Id) && Matches(candidate.Card.Name, name)
                && (permanent is null || candidate.Id < permanent.Id))
            {
                permanent = candidate;
            }
        }

        if (permanent is not null)
        {
            return permanent.Id;
        }

        for (int id = 0; id < player.CommanderCount; id++)
        {
            if (!player.CommanderInPlay[id] && !excluded.Contains(id) && Matches(player.Card(id).Name, name))
            {
                return id;
            }
        }

        foreach (int id in player.Hand)
        {
            if (!excluded.Contains(id) && Matches(player.Card(id).Name, name) && (best < 0 || id < best))
            {
                best = id;
            }
        }

        return best;
    }

    private int EntryCharge(GoldfishCard card, ReadOnlySpan<int> pending)
    {
        int charge = 0;
        foreach (int id in pending)
        {
            GoldfishCard piece = player.Card(id);
            if (piece.IsPermanent)
            {
                charge += piece.SpacecraftEntryCharge;
            }
        }

        return GoldfishStation.EntryCharge(player, card, charge);
    }

    private static bool Matches(string left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
}
