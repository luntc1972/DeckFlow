using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Executes the bounded Peregrin Took and Vending Machine artifact finishes.</summary>
internal sealed partial class TableGame
{
    private const string TookName = "Peregrin Took";
    private const string VendingName = "Nuka-Cola Vending Machine";
    private const string RosieName = "Rosie Cotton of South Lane";
    private const int TookFoodCost = 3;
    private const int TookVendingEntries = 6;

    /// <summary>Identifies the exact Peregrin Took and Vending Machine combo.</summary>
    internal static bool IsTookVendingLoop(GoldfishCombo combo) => combo.CardNames.Count == 2
        && combo.CardNames.Contains(TookName, StringComparer.OrdinalIgnoreCase)
        && combo.CardNames.Contains(VendingName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Lists the supported payoff cards available for the Took and Vending loop.</summary>
    internal static IEnumerable<string> TookVendingPayoffs(GoldfishCombo combo, IReadOnlyList<GoldfishCard> cards)
    {
        if (!IsTookVendingLoop(combo) || !cards.Any(IsTook) || !cards.Any(IsVendingMachine))
        {
            yield break;
        }

        if (cards.Any(IsRosie) && cards.Any(IsWalkingBallista))
        {
            yield return BallistaName;
        }

        if (cards.Any(IsMillAltar))
        {
            yield return AltarName;
        }
    }

    /// <summary>Checks Peregrin Took's two exact abilities required by the loop.</summary>
    private static bool IsTook(GoldfishCard card) => card.Name == TookName && card.IsCreature
        && card.OracleText.Contains("If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.", StringComparison.Ordinal)
        && HasOracleLine(card, "Sacrifice three Foods: Draw a card.");

    /// <summary>Recognizes the Vending Machine's supported Food sacrifice trigger.</summary>
    private static bool IsVendingMachine(GoldfishCard card) => card.Name == VendingName && card.Types.HasFlag(CardType.Artifact)
        && card.OracleText.Contains("Whenever you sacrifice a Food, create a tapped Treasure token.", StringComparison.Ordinal);

    /// <summary>Recognizes Rosie Cotton's token-triggered counter effect for the Ballista payoff.</summary>
    private static bool IsRosie(GoldfishCard card) => card.Name == RosieName && card.IsCreature
        && card.Effects.Any(effect => effect.Kind == EffectKind.OtherCreatureCounter && effect.Trigger == Trigger.AnyTokenMade);

    /// <summary>Attempts the funded Took and Vending loop with a supported payoff.</summary>
    private bool TryTookVendingPayoff(Seat caster, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || !caster.MainPhase || caster.Loss is not null || Finished || _queue.IsResolving
            || player.ResourceTokenCount(GoldfishTokenType.Food) < TookFoodCost)
        {
            return false;
        }

        Permanent? took = player.Board.Find(piece => !piece.Removed && piece.Creature && IsTook(piece.Card));
        Permanent? vending = player.Board.Find(piece => !piece.Removed && IsVendingMachine(piece.Card));
        bool mill = payoff == AltarName;
        Permanent? rosie = mill ? null : player.Board.Find(piece => !piece.Removed && piece.Creature && IsRosie(piece.Card));
        Permanent? converter = player.Board.Find(piece => !piece.Removed && (mill ? IsMillAltar(piece.Card) : IsWalkingBallista(piece.Card)));
        if (took is null || vending is null || converter is null || (!mill && rosie is null))
        {
            return false;
        }

        int draws = RequiredTookVendingDraws(caster, converter, took, mill);
        if (draws < 0 || draws > player.Library.Length)
        {
            return false;
        }

        List<Permanent> pieces = rosie is null ? [took, vending, converter] : [took, vending, rosie, converter];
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

        using var altarMill = player.ReplayAltarMill(mill, stackTokens: StackPilot is { UseCardModels: true });
        for (int step = 0; step < draws && ComboIntact(caster, pieces, []); step++)
        {
            int remaining = RequiredTookVendingDraws(caster, converter, took, mill);
            if (remaining <= 0 || remaining > player.Library.Length || !PlayTookVendingActivation(caster, mill))
            {
                break;
            }
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!mill && ComboIntact(caster, pieces, [])
            && FindBallistaShots(caster, converter, shots, out int count, out int required, modeledReplacement: took))
        {
            ResolveBallistaShots(caster, converter, shots[..count], required, byCombo: true);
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
        if (!FindBallistaShots(caster, converter, shots, out _, out int required, checkCounters: false, modeledReplacement: took))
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
        if (!player.TryPayTookVendingFood(TookFoodCost))
        {
            return false;
        }

        if (Finished || caster.Loss is not null)
        {
            return false;
        }

        bool generated = player.ResourceTokenCount(GoldfishTokenType.Food) == food
            && player.ResourceTokenCount(GoldfishTokenType.Treasure) == treasures + TookFoodCost;
        if (generated && mill && !player.StackAltarCombo)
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
