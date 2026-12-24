using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishCombos(GoldfishPlayer player, IReadOnlyList<GoldfishCombo> combos)
{
    private sealed record Attempt(GoldfishCombo Combo, IReadOnlyList<string> CardNames, string? Payoff, int MinimumCharge);

    private readonly IReadOnlyList<Attempt> _attempts = combos.Count == 0 ? [] : BuildAttempts(player.Cards, combos);
    private int _lastAttempt;
    private readonly List<Symbol> _symbols = new(12);

    private static IReadOnlyList<Attempt> BuildAttempts(IReadOnlyList<GoldfishCard> cards, IReadOnlyList<GoldfishCombo> combos)
    {
        var attempts = new List<Attempt>();
        foreach (GoldfishCombo combo in combos)
        {
            int pieceCount = combo.CardNames.Count;
            if (pieceCount is 0 or > 4)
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

        return attempts;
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

    internal bool TryWin()
    {
        if (_lastAttempt == player.Game.Turn || _attempts.Count == 0)
        {
            return false;
        }

        Span<int> pending = stackalloc int[5];
        Span<int> pieces = stackalloc int[5];
        Span<int> tapPieces = stackalloc int[5];
        foreach (Attempt combo in _attempts)
        {
            int pieceCount = 0;
            int handPieces = 0;
            int tapCount = 0;
            int generic = 0;
            int life = 0;
            bool ready = true;
            GoldfishPlayer.Permanent? boardTarget = null;
            int handTarget = -1;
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

                    if (!permanent.Land)
                    {
                        boardTarget ??= permanent;
                    }
                    continue;
                }

                Cost pieceCost = card.CastingCost;
                if (!pieceCost.IsPayable || card.IsLand
                    || (listedPiece && card.IsCreature && card.HasTapAbility && !card.HasHaste)
                    || (minimumCharge > 0 && EntryCharge(card, pending[..handPieces]) < minimumCharge))
                {
                    ready = false;
                    break;
                }

                if (card.IsPermanent && handTarget < 0)
                {
                    handTarget = id;
                }

                generic += pieceCost.Generic + player.Tax(id);
                life += pieceCost.Life;
                _symbols.AddRange(pieceCost.Symbols);
                pending[handPieces++] = id;
            }

            if (!ready)
            {
                continue;
            }

            var cost = new Cost
            {
                Generic = generic,
                Symbols = _symbols,
                Life = life,
            };
            if (!player.Mana.Pay(cost, unavailable: tapPieces[..tapCount]))
            {
                var rituals = player.Mana.PlanRituals(cost, unavailable: tapPieces[..tapCount],
                    pending: pending[..handPieces]);
                if (rituals is null)
                {
                    continue;
                }

                player.Mana.CastRituals(rituals, tapPieces[..tapCount]);
                return true;
            }

            _lastAttempt = player.Game.Turn;
            for (int i = 0; i < handPieces; i++)
            {
                player.TakeFromOrigin(pending[i]);
            }

            var stopped = player.Game.Finished ? GoldfishRival.Answer.Blank
                : player.Game.StopCombo(boardTarget is not null || handTarget >= 0);
            if (stopped == GoldfishRival.Answer.Removal && boardTarget is not null)
            {
                player.Remove(boardTarget);
            }

            for (int i = 0; i < handPieces && !player.Game.Finished; i++)
            {
                int id = pending[i];
                if ((stopped == GoldfishRival.Answer.Counterspell && i == 0)
                    || (stopped == GoldfishRival.Answer.Removal && boardTarget is null && id == handTarget))
                {
                    continue;
                }

                player.Resolve(id);
            }

            if (!player.Game.Finished && stopped == GoldfishRival.Answer.Blank)
            {
                if (combo.MinimumCharge > 0)
                {
                    Find(combo.Payoff!, out var chargedPayoff, minimumCharge: combo.MinimumCharge);
                    if (chargedPayoff is null)
                    {
                        return true;
                    }
                }

                player.Game.Result = Outcome.Combo;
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
        int charge = GoldfishStation.EntryCharge(player, card);
        foreach (int id in pending)
        {
            GoldfishCard piece = player.Card(id);
            if (piece.IsPermanent)
            {
                charge += piece.SpacecraftEntryCharge;
            }
        }

        return charge;
    }

    private static bool Matches(string left, string? right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
}
