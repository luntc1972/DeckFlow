using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Matches catalog combinations to deck slots and tests their availability in play.</summary>
internal sealed class GoldfishCombos(GoldfishPlayer player, IReadOnlyList<GoldfishCombos.Attempt> attempts)
{
    /// <summary>Describes a candidate line and its required pieces.</summary>
    internal sealed record Attempt(GoldfishCombo Combo, IReadOnlyList<string> CardNames, string? Payoff, int MinimumCharge,
        GoldfishComboPolicy.Loop? Replay = null, bool ResolveIndividually = false);

    /// <summary>Preserves required permanents and checks the remaining combo after proposed ritual payments.</summary>
    internal readonly record struct PendingLine(GoldfishCombos Owner, Attempt Combo, IReadOnlyList<GoldfishPlayer.Permanent>? Required)
    {
        internal bool CanFollow(ReadOnlySpan<int> pending, GoldfishCastingRestrictions.Projection earlier)
        {
            // Ritual planning does not commit an order. A successful ritual starts a fresh combo decision.
            Span<int> candidate = stackalloc int[pending.Length];
            pending.CopyTo(candidate);
            return Owner.OrderForCast(Combo, candidate, earlier);
        }
    }

    private readonly IReadOnlyList<Attempt> _attempts = attempts;
    private int _lastAttempt;
    private readonly List<Symbol> _symbols = new(12);

    /// <summary>Prepares the combinations that the pilot can attempt.</summary>
    internal static IReadOnlyList<Attempt> BuildAttempts(IReadOnlyList<GoldfishCard> cards, IReadOnlyList<GoldfishCombo> combos,
        GoldfishComboPolicy? policy = null)
    {
        policy ??= GoldfishCardRules.Default.ComboPolicy;
        var attempts = new List<Attempt>();
        foreach (GoldfishCombo combo in combos)
        {
            int pieceCount = combo.CardNames.Count;
            if (policy.RequiresIndividualResolution(combo.CardNames))
            {
                // Preserve search and discard priorities while resolving the cards through their own triggers.
                attempts.Add(new Attempt(combo, combo.CardNames, null, 0, ResolveIndividually: true));
                continue;
            }

            if (pieceCount is 0 or > 4 || policy.FindLoop(combo.CardNames) is not null)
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

    /// <summary>Adds lines eligible for consideration in multiplayer games.</summary>
    internal static IReadOnlyList<Attempt> AddTableAttempts(IReadOnlyList<Attempt> attempts, IReadOnlyList<GoldfishCard> cards,
        IReadOnlyList<GoldfishCombo> combos,
        GoldfishComboPolicy? policy = null)
    {
        policy ??= GoldfishCardRules.Default.ComboPolicy;
        List<Attempt>? tableAttempts = null;
        foreach (GoldfishCombo combo in combos)
        {
            if (policy.RequiresIndividualResolution(combo.CardNames))
            {
                continue;
            }

            if (policy.FindLoop(combo.CardNames) is not { } loop)
            {
                continue;
            }

            foreach (string payoff in TableGame.LoopPayoffs(loop, cards))
            {
                tableAttempts ??= new List<Attempt>(attempts);
                bool needsCounterSource = loop.Activate == GoldfishCard.EffectKind.SacrificeFoodForDraw
                    && cards.Any(card => card.Name == payoff && TableGame.IsCounterDamageSource(card));
                IReadOnlyList<string> pieces = needsCounterSource
                    ? [.. combo.CardNames, cards.First(TableGame.IsTokenCounterSource).Name, payoff]
                    : [.. combo.CardNames, payoff];
                tableAttempts.Add(new Attempt(combo, pieces, payoff, 0, Replay: loop));
            }
        }

        return tableAttempts?.AsReadOnly() ?? attempts;
    }

    /// <summary>Checks whether the card participates in a modeled line.</summary>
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

    /// <summary>Identifies the piece still needed for a candidate line.</summary>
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

    /// <summary>Checks whether a line is close enough to influence pilot decisions.</summary>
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

    /// <summary>Attempts a supported finish using available cards and resources.</summary>
    internal bool TryWin(bool boardOnly = false)
    {
        if (_lastAttempt == player.Driver.Turn)
        {
            return false;
        }

        if (player.Driver is TableGame.Seat seat && (seat.TryCounterDamageFinish() || seat.TryRepeatableUntapFinish()))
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
            if (combo.ResolveIndividually)
            {
                continue;
            }

            if (combo.Replay is { } loop)
            {
                if (player.Driver is TableGame.Seat pilot && pilot.TryReplay(loop, combo.Payoff!))
                {
                    _lastAttempt = player.Driver.Turn;
                    return true;
                }

                continue;
            }

            int pieceCount = 0;
            int handPieces = 0;
            int tapCount = 0;
            int sacrifices = 0;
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
                if (!pieceCost.IsPayable || card.IsLand || player.CannotCastSpells
                    || !player.TrySelectPlayerTarget(card, id, out _)
                    || (listedPiece && card.IsCreature && card.HasTapAbility && !card.HasHaste)
                    || (minimumCharge > 0 && EntryCharge(card, pending[..handPieces]) < minimumCharge))
                {
                    ready = false;
                    break;
                }

                if (card.SpellMode?.SacrificeCreature == true)
                {
                    sacrifices++;
                }
                generic += pieceCost.Generic + tax;
                life += pieceCost.Life;
                _symbols.AddRange(pieceCost.Symbols);
                pending[handPieces++] = id;
            }

            if (!ready || (boardOnly && handPieces > 0)
                || (sacrifices > 0 && player.Board.Count(piece => piece.Creature && !piece.Removed
                    && boardPieces?.Contains(piece) != true) < sacrifices))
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
            bool ordered = OrderForCast(combo, pending[..handPieces]);
            if (!table && !player.CanChooseComboModes(pending[..handPieces], boardPieces))
            {
                continue;
            }
            // A ritual may remove a current restriction as an additional cost.
            if (!ordered
                || !player.Mana.Pay(cost, spend: !table && player.SoloTriggers is null, unavailable: tapPieces[..tapCount]))
            {
                var rituals = player.Mana.PlanRituals(cost, unavailable: tapPieces[..tapCount],
                    pending: pending[..handPieces], line: new(this, combo, boardPieces));
                if (rituals is null)
                {
                    if (player.Mana.TryActivateDiscardManaFor(cost, unavailable: tapPieces[..tapCount], pending: pending[..handPieces]))
                    {
                        return true;
                    }

                    continue;
                }

                player.Mana.CastRituals(rituals, tapPieces[..tapCount], protectedPieces: boardPieces);
                return true;
            }

            if (player.Driver is TableGame.Seat reportSeat)
            {
                reportSeat.RecordCatalogAttempt();
            }

            _lastAttempt = player.Driver.Turn;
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

    private bool OrderForCast(Attempt combo, Span<int> pending, GoldfishCastingRestrictions.Projection earlier = default)
    {
        if (player.MayCastSequence(pending, earlier: earlier))
        {
            return true;
        }

        // Only a new restriction can make the order matter. There are at most four pieces and one payoff.
        foreach (int id in pending)
        {
            if (player.Card(id).CastingRestrictions.Count != 0)
            {
                return TryOrder(combo, pending, 0, earlier);
            }
        }
        return false;
    }

    private bool TryOrder(Attempt combo, Span<int> pending, int next, GoldfishCastingRestrictions.Projection earlier)
    {
        if (next == pending.Length)
        {
            return true;
        }
        for (int i = next; i < pending.Length; i++)
        {
            var card = player.Card(pending[i]);
            if (combo.MinimumCharge > 0 && Matches(card.Name, combo.Payoff)
                && EntryCharge(card, pending[..next]) < combo.MinimumCharge)
            {
                continue;
            }
            (pending[i], pending[next]) = (pending[next], pending[i]);
            if (player.MayCastSequence(pending[..(next + 1)], earlier: earlier) && TryOrder(combo, pending, next + 1, earlier))
            {
                return true;
            }
            (pending[i], pending[next]) = (pending[next], pending[i]);
        }
        return false;
    }

    /// <summary>Locates a matching piece for the candidate line.</summary>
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

    /// <summary>Determines the charge available when the piece enters.</summary>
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

    /// <summary>Tests a candidate card against a required combo piece.</summary>
    private static bool Matches(string left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
}
