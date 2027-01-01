using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Executes the bounded Food sacrifice and draw replay.</summary>
internal sealed partial class TableGame
{
    private static bool AddsFoodAndDrawsForFood(GoldfishCard card, int foodCost) => card.IsCreature
        && card.Effects.Any(effect => effect is { Trigger: Trigger.Continuous, MinimumCharge: 0, Replacement: { Batch: true } rule }
            && rule.Outputs == GoldfishTokenReplacement.Bit(GoldfishTokenType.Food))
        && card.Effects.Any(effect => effect is
        { Kind: EffectKind.SacrificeFoodForDraw, Trigger: Trigger.Activation, Amount: 1, MinimumCharge: 0 }
            && effect.ActivationFoodCost == foodCost);

    /// <summary>Recognizes a creature's token-triggered counter effect for counter damage.</summary>
    internal static bool IsTokenCounterSource(GoldfishCard card) => card.IsCreature
        && card.Effects.Any(effect => effect is
        { Kind: EffectKind.OtherCreatureCounter, Trigger: Trigger.AnyTokenMade, Amount: 1 });

    /// <summary>Attempts the funded Food draw loop with a supported payoff.</summary>
    private bool TryFoodDraw(Seat caster, GoldfishComboPolicy.Loop loop, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || !caster.MainPhase || caster.Loss is not null || Finished || _queue.IsResolving
            || player.ResourceTokenCount(GoldfishTokenType.Food) < loop.FoodCost)
        {
            return false;
        }

        Permanent? foodSource = player.Board.Find(piece => !piece.Removed && piece.Creature && loop.Accepts(0, piece.Card) && AddsFoodAndDrawsForFood(piece.Card, loop.FoodCost));
        Permanent? treasureSource = player.Board.Find(piece => !piece.Removed && loop.Accepts(1, piece.Card) && CreatesTreasureFromFood(piece.Card));
        var millSource = FindEntryMill(player, payoff);
        bool mill = millSource is not null;
        Permanent? counterSource = mill ? null : player.Board.Find(piece => !piece.Removed && piece.Creature && IsTokenCounterSource(piece.Card));
        Permanent? converter = millSource ?? FindCounterPayoff(player, payoff);
        if (foodSource is null || treasureSource is null || converter is null || (!mill && counterSource is null))
        {
            return false;
        }

        int draws = RequiredDraws(caster, converter, foodSource, mill, loop.FoodCost);
        if (draws < 0 || draws > player.Library.Length)
        {
            return false;
        }

        List<Permanent> pieces = counterSource is null ? [foodSource, treasureSource, converter] : [foodSource, treasureSource, counterSource, converter];
        caster.RecordCatalogAttempt();
        if (!ResolveComboPieces(caster, [], pieces, []))
        {
            return true;
        }

        draws = RequiredDraws(caster, converter, foodSource, mill, loop.FoodCost);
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
                int remaining = RequiredDraws(caster, converter, foodSource, mill, loop.FoodCost);
                if (remaining <= 0 || remaining > player.Library.Length || !PlayFoodDrawActivation(caster, mill, loop.FoodCost))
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
            && FindCounterShots(caster, converter, shots, out int count, out int required, modeledReplacement: foodSource))
        {
            ResolveCounterShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

    /// <summary>Computes how many draw activations are needed to reach the current payoff.</summary>
    private int RequiredDraws(Seat caster, Permanent converter, Permanent foodSource, bool mill, int foodCost)
    {
        // Each sacrificed Food creates one tapped Treasure and its replacement adds one Food.
        int entriesPerDraw = foodCost * 2;
        if (mill)
        {
            return CanMillTable(caster, modeledReplacement: foodSource)
                ? (RemainingOpponentCards(caster) + entriesPerDraw - 1) / entriesPerDraw
                : -1;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!FindCounterShots(caster, converter, shots, out _, out int required, checkCounters: false, modeledReplacement: foodSource))
        {
            return -1;
        }

        int perDraw = entriesPerDraw * caster.Player.CounterAmount(converter.Card, 1);
        return (Math.Max(0, required - converter.PowerCounters) + perDraw - 1) / perDraw;
    }

    /// <summary>Pays Food, accounts for resulting tokens and milling, and resolves the mandatory draw.</summary>
    private bool PlayFoodDrawActivation(Seat caster, bool mill, int foodCost)
    {
        GoldfishPlayer player = caster.Player;
        int food = player.ResourceTokenCount(GoldfishTokenType.Food);
        int treasures = player.ResourceTokenCount(GoldfishTokenType.Treasure);
        if (!player.TryPayFoodForDraw(foodCost, 1, reserveMandatoryDraws: true))
        {
            return false;
        }

        if (Finished || caster.Loss is not null)
        {
            return false;
        }

        bool generated = player.ResourceTokenCount(GoldfishTokenType.Food) == food
            && player.ResourceTokenCount(GoldfishTokenType.Treasure) == treasures + foodCost;
        if (generated && mill && !player.StackEntryMill)
        {
            foreach (Seat seat in Seats)
            {
                if (seat != caster && seat.Loss is null)
                {
                    seat.Player.MillFromTop(foodCost * 2, caster.Position);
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
