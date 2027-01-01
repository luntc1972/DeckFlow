using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Checks and resolves Walking Ballista's supported counter and damage abilities.</summary>
internal sealed partial class TableGame
{
    private const string BallistaCounterAbility = "{4}: Put a +1/+1 counter on this creature.";
    private static readonly GoldfishCard.Cost BallistaCounterCost = new() { Generic = 4 };

    /// <summary>Recognizes Walking Ballista by its supported casting cost and Oracle abilities.</summary>
    internal static bool IsWalkingBallista(GoldfishCard card) =>
        card.Name == "Walking Ballista" && card.IsCreature && card.Types.HasFlag(GoldfishCard.CardType.Artifact)
        && card.CastingCost.HasX
        && HasOracleLine(card, "This creature enters with X +1/+1 counters on it.")
        && HasOracleLine(card, "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.");

    /// <summary>Calculates the Ballista's current toughness from its base, counters, and modifiers.</summary>
    internal static int BallistaToughness(Permanent ballista) =>
        (ballista.BaseToughness ?? ballista.StartingPower) + ballista.PowerCounters
        + ballista.ToughnessAdjustment + ballista.TemporaryToughness;

    // Use the same candidate for mana decisions and the finish. FindBallistaShots still checks legality.
    internal static Permanent? FindBallistaWithDamage(Seat caster)
    {
        double required = 0;
        foreach (var seat in caster.Game.Seats)
        {
            if (seat != caster && seat.Loss is null)
            {
                required += Math.Ceiling(seat.Life);
            }
        }
        return caster.Player.Board.Find(piece => piece.Creature && !piece.Removed && piece.PowerCounters > 0
            && piece.PowerCounters >= required && IsWalkingBallista(piece.Card) && BallistaToughness(piece) > 0);
    }

    internal bool CanFinishAfterDoubling(Seat caster, Permanent investigator)
    {
        var ballista = caster.Player.BallistaAfterInvestigations(investigator, out int clues);
        if (ballista is null)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        return FindBallistaShots(caster, ballista, shots, out _, out int required, checkCounters: false)
            && 2L * ballista.PowerCounters + clues >= required;
    }

    /// <summary>Pays for supported Ballista counter activations when they contribute to a viable finish.</summary>
    private void GrowWalkingBallista(Seat caster)
    {
        GoldfishPlayer player = caster.Player;
        if (!player.HasWalkingBallista || caster != _active || !caster.MainPhase || _queue.IsResolving)
        {
            return;
        }

        Permanent? ballista = player.Board.Find(piece => piece.Creature && !piece.Removed && IsWalkingBallista(piece.Card)
            && HasOracleLine(piece.Card, BallistaCounterAbility));
        if (ballista is null)
        {
            return;
        }

        while (!Finished && caster.Loss is null && !ballista.Removed)
        {
            if (TryWalkingBallistaFinish(caster)
                || (StackPilot is { UseCardModels: true } && FindBallistaWithDamage(caster) is not null)
                || !player.Mana.Pay(BallistaCounterCost, reserve: player.Policy.TableReserve())
                || Finished || caster.Loss is not null || ballista.Removed)
            {
                return;
            }

            GoldfishEffects.AddPowerCounters(player, ballista, 1);
        }
    }

    /// <summary>Checks whether available Ballista counters can legally eliminate the opposing seats.</summary>
    private bool TryWalkingBallistaFinish(Seat caster)
    {
        if (!caster.Player.HasWalkingBallista || caster != _active || caster.Loss is not null || !caster.MainPhase || Finished || _queue.IsResolving)
        {
            return false;
        }

        Permanent? ballista = StackPilot is { UseCardModels: true }
            ? FindBallistaWithDamage(caster)
            : caster.Player.Board.Find(piece => piece.Creature && !piece.Removed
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

    internal bool CanShootPlayer(Seat target) =>
        target.Loss is null && !target.ProtectedUntilUntap && StackPilot?.HasPlayerHexproof(target.Position) != true
        && !target.Player.Board.Exists(piece => !piece.Removed && HasOracleLine(piece.Card, "You have hexproof."));

    internal bool CanRespondWithBallista(Seat caster, Seat target) =>
        CanShootPlayer(target) && CanEvaluateBallistaDamage(caster);

    internal bool CanEvaluateBallistaDamage(Seat caster) =>
        !Seats.Any(seat => seat.Loss is null
            && seat.Player.Board.Exists(piece => HasUnresolvedFinishEffect(piece, seat != caster)));

    internal void ResolveBallistaDamage(int controller, int target)
    {
        ChangeLife([new LifeChange(target, -1, controller, TableLossCause.Drain)]);
        WonByWalkingBallista = Seats[controller].Loss is null && Seats[target].Life <= 0
            && Seats.All(seat => seat.Position == controller || seat.Position == target || seat.Loss is not null);
    }

    /// <summary>Spends Ballista counters and applies the selected damage assignments.</summary>
    private void ResolveBallistaShots(Seat caster, Permanent ballista, ReadOnlySpan<LifeChange> shots, int required,
        bool byCombo = false)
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
            ChangeLife(shots, byCombo: byCombo);
            StackPilot?.FinishModelAction();
            WonByWalkingBallista = caster.Loss is null && Seats.All(seat => seat == caster || seat.Loss is not null);
        }
    }

    /// <summary>Builds the required target and damage assignments for a supported Ballista finish.</summary>
    private bool FindBallistaShots(Seat caster, Permanent ballista, Span<LifeChange> shots, out int count, out int required,
        bool checkCounters = true, Permanent? modeledReplacement = null)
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

            if (seat.Player.Board.Any(piece => piece != modeledReplacement && HasUnresolvedFinishEffect(piece, seat != caster))
                || seat != caster && seat.Player.Hand.Any(id => HasUnresolvedFinishResponse(seat.Player.Card(id))))
            {
                return false;
            }

            if (seat == caster)
            {
                continue;
            }

            if (!CanShootPlayer(seat))
            {
                return false;
            }

            double damage = Math.Ceiling(seat.Life);
            if (!double.IsFinite(damage) || damage <= 0 || damage > int.MaxValue - required
                || (checkCounters && damage > ballista.PowerCounters - required))
            {
                return false;
            }

            required += (int)damage;
            shots[count++] = new LifeChange(seat.Position, -damage, caster.Position, TableLossCause.Drain);
        }

        return count > 0;
    }
}
