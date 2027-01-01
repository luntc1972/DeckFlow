using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Checks and resolves abilities that spend +1/+1 counters to deal damage.</summary>
internal sealed partial class TableGame
{
    /// <summary>Only a bound damage ability can turn counters into individual shots.</summary>
    internal static bool IsCounterDamageSource(GoldfishCard card) =>
        card.CounterDamage is { } rule && card.IsCreature && card.CastingCost.HasX
        && card.Types.HasFlag(GoldfishCard.CardType.Artifact)
        && card.OracleText == rule.BoundText;

    private static IEnumerable<string> CounterDamagePayoffs(IReadOnlyList<GoldfishCard> cards) =>
        cards.Where(IsCounterDamageSource).Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Calculates current toughness from its base, counters, and modifiers.</summary>
    internal static int OutletToughness(Permanent outlet) =>
        (outlet.BaseToughness ?? outlet.StartingPower) + outlet.PowerCounters
        + outlet.ToughnessAdjustment + outlet.TemporaryToughness;

    // Use the same candidate for mana decisions and the finish. FindCounterShots still checks legality.
    private static double LethalCounterCount(Seat caster)
    {
        double required = 0;
        foreach (var seat in caster.Game.Seats)
        {
            if (seat != caster && seat.Loss is null)
            {
                required += Math.Ceiling(seat.Life);
            }
        }
        return required;
    }

    internal static Permanent? FindLethalOutlet(Seat caster)
    {
        double required = LethalCounterCount(caster);
        return caster.Player.Board.Find(piece => piece.Creature && !piece.Removed && piece.PowerCounters > 0
            && piece.PowerCounters >= required && IsCounterDamageSource(piece.Card) && OutletToughness(piece) > 0);
    }

    private static Permanent? FindCounterPayoff(GoldfishPlayer player, string name) =>
        player.Board.Where(piece => piece.Card.Name == name && piece.Creature && !piece.Removed
            && IsCounterDamageSource(piece.Card) && OutletToughness(piece) > 0)
            .MaxBy(piece => piece.PowerCounters);

    internal bool CanFinishAfterDoubling(Seat caster, Permanent investigator)
    {
        var outlet = caster.Player.OutletAfterInvestigations(investigator, out int clues);
        if (outlet is null)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        return FindCounterShots(caster, outlet, shots, out _, out int required, checkCounters: false)
            && 2L * outlet.PowerCounters + clues >= required;
    }

    /// <summary>Pays for additional counters when they contribute to a viable finish.</summary>
    private void GrowCounterDamage(Seat caster)
    {
        GoldfishPlayer player = caster.Player;
        if (!player.HasCounterDamage || caster != _active || !caster.MainPhase || _queue.IsResolving)
        {
            return;
        }

        if (StackPilot is { UseCardModels: true } stack && !stack.PrepareActivation(caster))
        {
            return;
        }

        double required = LethalCounterCount(caster);
        Permanent? outlet = player.Board.Where(piece => piece.Creature && !piece.Removed && IsCounterDamageSource(piece.Card)
                && piece.Card.CounterDamage is { CanGrow: true } && OutletToughness(piece) > 0)
            .MinBy(piece => Math.Max(0, required - piece.PowerCounters) * piece.Card.CounterDamage!.AddCounterCost);
        if (outlet is null)
        {
            return;
        }

        var cost = outlet.Card.CounterDamage!.GrowthCost;
        while (!Finished && caster.Loss is null && !outlet.Removed)
        {
            if (TryCounterDamageFinish(caster)
                || (StackPilot is { UseCardModels: true } && FindLethalOutlet(caster) is not null))
            {
                return;
            }

            var reserve = player.Policy.TableReserve();
            if (StackPilot is { UseCardModels: true } pilot)
            {
                var effect = new GoldfishCard.Effect(GoldfishCard.EffectKind.SourceCounter, GoldfishCard.Trigger.Activation, 1);
                if (!pilot.ActivatePaidEffect(caster, outlet, effect, cost, reserve))
                {
                    return;
                }
                continue;
            }
            if (!player.Mana.Pay(cost, reserve: reserve) || Finished || caster.Loss is not null || outlet.Removed)
            {
                return;
            }
            GoldfishEffects.AddPowerCounters(player, outlet, 1);
        }
    }

    /// <summary>Checks whether the available counters can legally eliminate the opposing seats.</summary>
    private bool TryCounterDamageFinish(Seat caster)
    {
        if (!caster.Player.HasCounterDamage || caster != _active || caster.Loss is not null || !caster.MainPhase || Finished || _queue.IsResolving)
        {
            return false;
        }

        Permanent? outlet = FindLethalOutlet(caster);
        if (outlet is null)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!FindCounterShots(caster, outlet, shots, out int count, out int required))
        {
            return false;
        }

        if (!ResolveComboPieces(caster, [], [outlet], [])
            || Finished || outlet.Removed || !caster.Player.Board.Contains(outlet)
            || !FindCounterShots(caster, outlet, shots, out count, out required))
        {
            return true;
        }

        ResolveCounterShots(caster, outlet, shots[..count], required);
        return true;
    }

    internal bool CanShootPlayer(Seat target) =>
        target.Loss is null && !target.ProtectedUntilUntap && StackPilot?.HasPlayerHexproof(target.Position) != true
        && !target.Player.Board.Exists(piece => !piece.Removed && HasOracleLine(piece.Card, "You have hexproof."));

    internal bool CanRespondWithCounters(Seat caster, Seat target) =>
        CanShootPlayer(target) && CanEvaluateCounterDamage(caster);

    internal bool CanEvaluateCounterDamage(Seat caster) =>
        !Seats.Any(seat => seat.Loss is null
            && seat.Player.Board.Exists(piece => HasUnresolvedFinishEffect(piece, seat != caster)));

    internal void ResolveCounterDamage(int controller, int target)
    {
        ChangeLife([new LifeChange(target, -1, controller, TableLossCause.Drain)]);
        WonByCounterDamage = Seats[controller].Loss is null && Seats[target].Life <= 0
            && Seats.All(seat => seat.Position == controller || seat.Position == target || seat.Loss is not null);
    }

    /// <summary>Spends counters and applies the selected damage assignments.</summary>
    private void ResolveCounterShots(Seat caster, Permanent outlet, ReadOnlySpan<LifeChange> shots, int required,
        bool byCombo = false)
    {
        // The shots have been activated. The source can die while paying the final cost.
        outlet.PowerCounters -= required;
        outlet.Power -= required;
        if (OutletToughness(outlet) <= 0)
        {
            caster.Player.RemoveCreatures([outlet]);
        }

        if (!Finished && caster.Loss is null)
        {
            ChangeLife(shots, byCombo: byCombo);
            StackPilot?.FinishModelAction();
            WonByCounterDamage = caster.Loss is null && Seats.All(seat => seat == caster || seat.Loss is not null);
        }
    }

    /// <summary>Builds the required target and damage assignments for lethal counter damage.</summary>
    private bool FindCounterShots(Seat caster, Permanent outlet, Span<LifeChange> shots, out int count, out int required,
        bool checkCounters = true, Permanent? modeledReplacement = null)
    {
        count = 0;
        required = 0;
        if (!outlet.Creature || OutletToughness(outlet) <= 0)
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
                || (checkCounters && damage > outlet.PowerCounters - required))
            {
                return false;
            }

            required += (int)damage;
            shots[count++] = new LifeChange(seat.Position, -damage, caster.Position, TableLossCause.Drain);
        }

        return count > 0;
    }
}
