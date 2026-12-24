using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishCombos(GoldfishPlayer player, IReadOnlyList<GoldfishCombo> combos)
{
    private int _lastAttempt;
    private readonly List<Symbol> _symbols = new(12);

    internal bool IsPiece(string name)
    {
        foreach (GoldfishCombo combo in combos)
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

        foreach (GoldfishCombo combo in combos)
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

            if (contains)
            {
                best = Math.Min(best, missing);
            }
        }

        return best;
    }

    internal bool TryWin()
    {
        if (_lastAttempt == player.Game.Turn || combos.Count == 0)
        {
            return false;
        }

        Span<int> pending = stackalloc int[4];
        Span<int> pieces = stackalloc int[4];
        Span<int> tapPieces = stackalloc int[4];
        foreach (GoldfishCombo combo in combos)
        {
            if (combo.CardNames.Count is 0 or > 4)
            {
                continue;
            }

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
                int id = Find(piece, out var permanent, pieces[..pieceCount]);
                if (id < 0)
                {
                    ready = false;
                    break;
                }

                pieces[pieceCount++] = id;
                GoldfishCard card = player.Card(id);
                if (permanent is not null)
                {
                    if (permanent.Creature && card.HasTapAbility)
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
                if (!pieceCost.IsPayable || card.IsLand || (card.IsCreature && card.HasTapAbility && !card.HasHaste))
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
                player.Game.Result = Outcome.Combo;
            }

            return true;
        }

        return false;
    }

    private int Find(string name, out GoldfishPlayer.Permanent? permanent, ReadOnlySpan<int> excluded = default)
    {
        permanent = null;
        int best = -1;
        foreach (var candidate in player.Board)
        {
            if (candidate.Id >= 0 && !excluded.Contains(candidate.Id) && Matches(candidate.Card.Name, name)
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

    private static bool Matches(string left, string right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);
}
