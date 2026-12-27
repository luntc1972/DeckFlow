using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class TableGame
{
    private IEnumerable<Seat> AnsweringSeats(Seat caster)
    {
        int start = Array.IndexOf(Order, _active?.Position ?? caster.Position);
        for (int offset = 0; offset < Order.Length; offset++)
        {
            Seat seat = Seats[Order[(start + offset) % Order.Length]];
            if (seat != caster && seat.Loss is null)
            {
                yield return seat;
            }
        }
    }

    private bool AnswerSpell(Seat caster, GoldfishCard spell, bool wins = false)
    {
        if (Finished || TableCounterspell.CannotBeCountered(spell)
            || (!wins && spell.ManaValue < 5))
        {
            return false;
        }

        foreach (Seat seat in AnsweringSeats(caster))
        {
            if (!wins && OpponentWithHighestThreat(seat) != caster)
            {
                continue;
            }

            GoldfishPlayer player = seat.Player;
            foreach (int id in player.HandWithFreeAnswersFirst())
            {
                if (!TableCounterspell.Matches(player.Card(id), spell)
                    || !player.Mana.Pay(player.CostToPay(id, out int tax), tax, effectLife: GoldfishPolicy.LifeLoss(player, id)))
                {
                    continue;
                }

                caster.SpellsCountered++;
                seat.CounterspellsUsed++;
                player.TakeFromOrigin(id);
                player.Resolve(id);
                return true;
            }
        }

        return false;
    }

    private bool ResolveComboPieces(Seat caster, ReadOnlySpan<int> pending, List<Permanent>? boardPieces, ReadOnlySpan<int> tapPieces)
    {
        GoldfishPlayer player = caster.Player;
        using var castScope = player.Driver.DeferCastTriggers();
        var pieces = boardPieces ?? new List<Permanent>();
        if (pending.IsEmpty && AnswerComboWithRemoval(caster, pieces))
        {
            return false;
        }

        for (int i = 0; i < pending.Length; i++)
        {
            int id = pending[i];
            GoldfishCard spell = player.Card(id);
            if (!ComboIntact(caster, pieces, tapPieces) || !ComboPieceAvailable(player, id)
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax, reserve: RemainingCost(player, pending[(i + 1)..]),
                    unavailable: tapPieces, effectLife: GoldfishPolicy.LifeLoss(player, id), persistentReserve: false))
            {
                return false;
            }

            player.TakeFromOrigin(id);
            bool last = i == pending.Length - 1;
            if (AnswerSpell(caster, spell, wins: last))
            {
                caster.CombosStopped++;
                return false;
            }

            bool removed = last && AnswerComboWithRemoval(caster, pieces);
            if (Finished || caster.Loss is not null)
            {
                return false;
            }

            player.Resolve(id);
            if (spell.IsPermanent && player.Board.Find(permanent => permanent.Id == id) is { } piece)
            {
                pieces.Add(piece);
            }
            else if (spell.IsPermanent)
            {
                return false;
            }

            if (removed)
            {
                return false;
            }
        }

        return ComboIntact(caster, pieces, tapPieces);
    }

    private bool ComboIntact(Seat caster, List<Permanent> pieces, ReadOnlySpan<int> tapPieces)
    {
        if (Finished || caster.Loss is not null)
        {
            return false;
        }

        foreach (Permanent piece in pieces)
        {
            if (piece.Removed || (tapPieces.Contains(piece.Id) && piece.Tapped))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ComboPieceAvailable(GoldfishPlayer player, int id) =>
        id < player.CommanderCount ? !player.CommanderInPlay[id] : player.Hand.Contains(id);

    private static Cost? RemainingCost(GoldfishPlayer player, ReadOnlySpan<int> pending)
    {
        if (pending.IsEmpty)
        {
            return null;
        }

        int generic = 0;
        int life = 0;
        var symbols = new List<Symbol>();
        foreach (int id in pending)
        {
            Cost cost = player.CostToPay(id, out int tax);
            generic += cost.Generic + tax;
            life += cost.Life + GoldfishPolicy.LifeLoss(player, id);
            symbols.AddRange(cost.Symbols);
        }

        return new Cost { Generic = generic, Life = life, Symbols = symbols };
    }

    private bool AnswerComboWithRemoval(Seat caster, List<Permanent> pieces)
    {
        if (Finished || caster.Loss is not null || pieces.Count == 0)
        {
            return false;
        }

        foreach (Seat seat in AnsweringSeats(caster))
        {
            foreach (Permanent piece in pieces)
            {
                if (TryInstantRemoval(seat, caster, piece))
                {
                    caster.CombosStopped++;
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool TryInstantRemoval(Seat seat, Seat owner, Permanent permanent)
    {
        if (seat.Loss is not null || owner.Loss is not null || permanent.Removed)
        {
            return false;
        }

        GoldfishPlayer player = seat.Player;
        if (!player.Hand.Any(id =>
        {
            GoldfishCard spell = player.Card(id);
            return spell.Types.HasFlag(CardType.Instant)
                && spell.TableInteraction.Kind == TableRemoval.Kind.Targeted
                && spell.TableInteraction.Matches(owner, permanent);
        }))
        {
            return false;
        }

        Cost? reserve = player.Policy.TableReserve();
        foreach (int id in player.HandWithFreeAnswersFirst())
        {
            GoldfishCard spell = player.Card(id);
            var removal = spell.TableInteraction;
            if (!spell.Types.HasFlag(CardType.Instant) || removal.Kind != TableRemoval.Kind.Targeted
                || !removal.Matches(owner, permanent)
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax, reserve: reserve, effectLife: GoldfishPolicy.LifeLoss(player, id)))
            {
                continue;
            }

            using var castScope = player.Driver.DeferCastTriggers();
            player.TakeFromOrigin(id);
            new TableRemoval.Target(owner, permanent, removal.Exile).Resolve();
            player.Resolve(id);
            return true;
        }

        return false;
    }

    private void WinByCombo(Seat caster)
    {
        foreach (Seat seat in Seats)
        {
            if (seat != caster)
            {
                Eliminate(seat, TableLossCause.Combo, caster.Position);
            }
        }

        CheckOutcome();
    }
}
