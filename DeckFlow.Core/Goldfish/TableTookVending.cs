using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Executes the bounded Peregrin Took and Vending Machine artifact finishes.</summary>
internal sealed partial class TableGame
{
    private const string TookName = "Peregrin Took";
    private const string VendingName = "Nuka-Cola Vending Machine";
    private const int LoopFoodCost = 3;
    private const int TookVendingEntries = 6;

    /// <summary>Identifies the exact Peregrin Took and Vending Machine combo.</summary>
    internal static bool IsTookVendingLoop(GoldfishCombo combo) => combo.CardNames.Count == 2
        && combo.CardNames.Contains(TookName, StringComparer.OrdinalIgnoreCase)
        && combo.CardNames.Contains(VendingName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Lists the supported payoff cards available for the Took and Vending loop.</summary>
    internal static IEnumerable<string> TookVendingPayoffs(GoldfishCombo combo, IReadOnlyList<GoldfishCard> cards)
    {
        if (!IsTookVendingLoop(combo) || !cards.Any(AddsFoodAndDrawsForFood) || !cards.Any(IsNativeVendingMachine))
        {
            yield break;
        }

        if (cards.Any(IsTokenCounterSource))
        {
            foreach (string payoff in CounterDamagePayoffs(cards))
            {
                yield return payoff;
            }
        }

        foreach (string payoff in EntryMillPayoffs(cards))
        {
            yield return payoff;
        }
    }

    /// <summary>Require the exact resource yield and draw rate used by this finite replay.</summary>
    private static bool AddsFoodAndDrawsForFood(GoldfishCard card) => card.IsCreature
        && card.Effects.Any(effect => effect is { Trigger: Trigger.Continuous, MinimumCharge: 0, Replacement: { Batch: true } rule }
            && rule.Outputs == GoldfishTokenReplacement.Bit(GoldfishTokenType.Food))
        && card.Effects.Any(effect => effect is
        { Kind: EffectKind.SacrificeFoodForDraw, Trigger: Trigger.Activation, ActivationFoodCost: LoopFoodCost, Amount: 1 });

    /// <summary>Recognizes a creature's token-triggered counter effect for counter damage.</summary>
    internal static bool IsTokenCounterSource(GoldfishCard card) => card.IsCreature
        && card.Effects.Any(effect => effect is
        { Kind: EffectKind.OtherCreatureCounter, Trigger: Trigger.AnyTokenMade, Amount: 1 });

    /// <summary>Attempts the funded Took and Vending loop with a supported payoff.</summary>
    private bool TryTookVendingPayoff(Seat caster, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || !caster.MainPhase || caster.Loss is not null || Finished || _queue.IsResolving
            || player.ResourceTokenCount(GoldfishTokenType.Food) < LoopFoodCost)
        {
            return false;
        }

        Permanent? took = player.Board.Find(piece => !piece.Removed && piece.Creature && AddsFoodAndDrawsForFood(piece.Card));
        Permanent? vending = player.Board.Find(piece => !piece.Removed && IsNativeVendingMachine(piece.Card));
        var millSource = FindEntryMill(player, payoff);
        bool mill = millSource is not null;
        Permanent? counterSource = mill ? null : player.Board.Find(piece => !piece.Removed && piece.Creature && IsTokenCounterSource(piece.Card));
        Permanent? converter = millSource ?? FindCounterPayoff(player, payoff);
        if (took is null || vending is null || converter is null || (!mill && counterSource is null))
        {
            return false;
        }

        int draws = RequiredTookVendingDraws(caster, converter, took, mill);
        if (draws < 0 || draws > player.Library.Length)
        {
            return false;
        }

        List<Permanent> pieces = counterSource is null ? [took, vending, converter] : [took, vending, counterSource, converter];
        caster.RecordCatalogAttempt();
        if (!ResolveComboPieces(caster, [], pieces, []))
        {
            return true;
        }

        draws = RequiredTookVendingDraws(caster, converter, took, mill);
        if (draws < 0 || draws > player.Library.Length)
        {
            return true;
        }

        using var entryMill = player.ReplayEntryMill(mill, stackTokens: StackPilot is { UseCardModels: true });
        var previous = player.PreferredCounterTarget;
        player.PreferredCounterTarget = mill ? previous : converter;
        try
        {
            for (int step = 0; step < draws && ComboIntact(caster, pieces, []); step++)
            {
                int remaining = RequiredTookVendingDraws(caster, converter, took, mill);
                if (remaining <= 0 || remaining > player.Library.Length || !PlayTookVendingActivation(caster, mill))
                {
                    break;
                }
            }
        }
        finally
        {
            player.PreferredCounterTarget = previous;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!mill && ComboIntact(caster, pieces, [])
            && FindCounterShots(caster, converter, shots, out int count, out int required, modeledReplacement: took))
        {
            ResolveCounterShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

    /// <summary>Computes how many draw activations are needed to reach the current payoff.</summary>
    private int RequiredTookVendingDraws(Seat caster, Permanent converter, Permanent took, bool mill)
    {
        if (mill)
        {
            return CanMillTable(caster, modeledReplacement: took)
                ? (RemainingOpponentCards(caster) + TookVendingEntries - 1) / TookVendingEntries
                : -1;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!FindCounterShots(caster, converter, shots, out _, out int required, checkCounters: false, modeledReplacement: took))
        {
            return -1;
        }

        int perDraw = TookVendingEntries * caster.Player.CounterAmount(converter.Card, 1);
        return (Math.Max(0, required - converter.PowerCounters) + perDraw - 1) / perDraw;
    }

    /// <summary>Pays three Food, accounts for resulting tokens and milling, and resolves the mandatory draw.</summary>
    private bool PlayTookVendingActivation(Seat caster, bool mill)
    {
        GoldfishPlayer player = caster.Player;
        int food = player.ResourceTokenCount(GoldfishTokenType.Food);
        int treasures = player.ResourceTokenCount(GoldfishTokenType.Treasure);
        if (!player.TryPayFoodForDraw(LoopFoodCost, 1, reserveMandatoryDraws: true))
        {
            return false;
        }

        if (Finished || caster.Loss is not null)
        {
            return false;
        }

        bool generated = player.ResourceTokenCount(GoldfishTokenType.Food) == food
            && player.ResourceTokenCount(GoldfishTokenType.Treasure) == treasures + LoopFoodCost;
        if (generated && mill && !player.StackEntryMill)
        {
            foreach (Seat seat in Seats)
            {
                if (seat != caster && seat.Loss is null)
                {
                    seat.Player.MillFromTop(TookVendingEntries, caster.Position);
                }
            }
        }

        // The draw remains mandatory after the Food payments and their resulting triggers.
        if (caster.Loss is null && !Finished)
        {
            player.Draw(1);
            StackPilot?.FinishModelAction();
        }

        return generated;
    }
}
