using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class TableGame
{
    internal static bool IsWalkingBallista(GoldfishCard card) =>
        card.Name == "Walking Ballista" && card.IsCreature && card.Types.HasFlag(GoldfishCard.CardType.Artifact)
        && card.CastingCost.HasX
        && HasOracleLine(card, "This creature enters with X +1/+1 counters on it.")
        && HasOracleLine(card, "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.");

    internal static int BallistaToughness(Permanent ballista) =>
        (ballista.BaseToughness ?? ballista.StartingPower) + ballista.PowerCounters
        + ballista.ToughnessAdjustment + ballista.TemporaryToughness;

    private bool TryWalkingBallistaFinish(Seat caster)
    {
        if (!caster.Player.HasWalkingBallista || caster != _active || caster.Loss is not null || !caster.MainPhase || Finished || _queue.IsResolving)
        {
            return false;
        }

        Permanent? ballista = caster.Player.Board.Find(piece => piece.Creature && !piece.Removed
            && piece.PowerCounters > 0 && IsWalkingBallista(piece.Card) && BallistaToughness(piece) > 0);
        if (ballista is null)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!FindBallistaShots(caster, ballista, shots, out int count, out int required))
        {
            return false;
        }

        if (!ResolveComboPieces(caster, [], [ballista], [])
            || Finished || ballista.Removed || !caster.Player.Board.Contains(ballista)
            || !FindBallistaShots(caster, ballista, shots, out count, out required))
        {
            return true;
        }

        ResolveBallistaShots(caster, ballista, shots[..count], required);
        return true;
    }

    private void ResolveBallistaShots(Seat caster, Permanent ballista, ReadOnlySpan<LifeChange> shots, int required)
    {
        // The shots have been activated. A Ballista that dies to its own counter cost no longer needs to stay in play.
        ballista.PowerCounters -= required;
        ballista.Power -= required;
        if (BallistaToughness(ballista) <= 0)
        {
            caster.Player.RemoveCreatures([ballista]);
        }

        if (!Finished && caster.Loss is null)
        {
            ChangeLife(shots);
            WonByWalkingBallista = caster.Loss is null && Seats.All(seat => seat == caster || seat.Loss is not null);
        }
    }

    private bool FindBallistaShots(Seat caster, Permanent ballista, Span<LifeChange> shots, out int count, out int required,
        bool checkCounters = true)
    {
        count = 0;
        required = 0;
        if (!ballista.Creature || BallistaToughness(ballista) <= 0)
        {
            return false;
        }

        foreach (Seat seat in Seats)
        {
            if (seat.Loss is not null)
            {
                continue;
            }

            if (seat.Player.Board.Any(piece => HasUnresolvedFinishEffect(piece, seat != caster))
                || seat != caster && seat.Player.Hand.Any(id => HasUnresolvedFinishResponse(seat.Player.Card(id))))
            {
                return false;
            }

            if (seat == caster)
            {
                continue;
            }

            double damage = Math.Ceiling(seat.Life);
            if (damage <= 0 || (checkCounters && damage > ballista.PowerCounters - required))
            {
                return false;
            }

            required += (int)damage;
            shots[count++] = new LifeChange(seat.Position, -damage, caster.Position, TableLossCause.Drain);
        }

        return count > 0;
    }
}
