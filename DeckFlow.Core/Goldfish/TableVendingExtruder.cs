using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Replays the supported Vending Machine, Manufactor, and Extruder engine.</summary>
internal sealed partial class TableGame
{
    private const string VendingMachineName = "Nuka-Cola Vending Machine";
    private const string ManufactorOracle = "If you would create a Clue, Food, or Treasure token, instead create one of each.";

    /// <summary>Identifies the exact three-card artifact engine.</summary>
    internal static bool IsVendingExtruderLoop(GoldfishCombo combo) =>
        combo.CardNames.Count == 3
        && combo.CardNames.Contains(VendingMachineName, StringComparer.OrdinalIgnoreCase)
        && combo.CardNames.Contains(ManufactorName, StringComparer.OrdinalIgnoreCase)
        && combo.CardNames.Contains(ExtruderName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks that Vending Machine has the supported Food replacement pathway.</summary>
    private static bool IsNativeVendingMachine(GoldfishCard card) =>
        card.Name == VendingMachineName && card.Types.HasFlag(CardType.Artifact)
        && card.Effects.Any(effect => effect.Kind == EffectKind.Treasure && effect.Trigger == Trigger.TokenSacrificed
            && effect.TokenType == GoldfishTokenType.Food && effect.Amount == 1 && effect.TokensEnterTapped);

    /// <summary>Checks that Academy Manufactor has the modeled artifact-token replacement.</summary>
    private static bool IsNativeManufactor(GoldfishCard card) =>
        card.Name == ManufactorName && card.Types.HasFlag(CardType.Artifact)
        && card.OracleText.Trim() == ManufactorOracle
        && card.Effects.Any(effect => effect.Kind == EffectKind.ReplaceClueFoodTreasure && effect.Trigger == Trigger.Continuous);

    /// <summary>Attempts the finite artifact loop with the existing Altar or Ballista payoff.</summary>
    private bool TryVendingExtruderPayoff(Seat caster, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || caster.Loss is not null || !caster.MainPhase || Finished || _queue.IsResolving
            || !_queue.HasRoom || player.ResourceTokenCount(GoldfishTokenType.Food) == 0)
        {
            return false;
        }

        Permanent? vending = player.Board.Find(piece => !piece.Removed && IsNativeVendingMachine(piece.Card));
        Permanent? manufactor = player.Board.Find(piece => !piece.Removed && IsNativeManufactor(piece.Card));
        Permanent? extruder = player.Board.Find(IsUsableExtruder);
        bool mill = payoff == AltarName;
        Permanent? converter = player.Board.Find(piece => !piece.Removed && (mill ? IsMillAltar(piece.Card) : IsWalkingBallista(piece.Card)));
        if (vending is null || manufactor is null || extruder is null || converter is null)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        int required = 0;
        if (mill ? !CanMillTable(caster, modeledReplacement: manufactor)
            : !FindBallistaShots(caster, converter, shots, out _, out required, checkCounters: false, modeledReplacement: manufactor)
                || required <= converter.PowerCounters)
        {
            return false;
        }

        // Each paid activation can create three permanents or add one counter before any bonuses.
        int iterations = mill ? (RemainingOpponentCards(caster) + 2) / 3 : required - converter.PowerCounters;
        List<Permanent> pieces = [vending, manufactor, extruder, converter];
        Permanent target = mill ? extruder : converter;
        using var altarMill = player.ReplayAltarMill(mill, stackTokens: StackPilot is { UseCardModels: true });
        for (int iteration = 0; iteration < iterations && _queue.HasRoom; iteration++)
        {
            if (Finished || caster.Loss is not null || pieces.Any(piece => piece.Removed)
                || (mill ? !CanMillTable(caster, modeledReplacement: manufactor) : converter.PowerCounters >= required))
            {
                break;
            }

            caster.RecordCatalogAttempt();
            if (!ResolveComboPieces(caster, [], pieces, []) || Finished || caster.Loss is not null
                || !TryVendingExtruderActivation(caster, target, mill ? converter : null))
            {
                break;
            }
        }

        if (!mill && !Finished && caster.Loss is null && !converter.Removed && !manufactor.Removed
            && FindBallistaShots(caster, converter, shots, out int count, out _, modeledReplacement: manufactor)
            && ResolveComboPieces(caster, [], [converter], []) && !converter.Removed && !manufactor.Removed
            && FindBallistaShots(caster, converter, shots, out count, out required, modeledReplacement: manufactor))
        {
            ResolveBallistaShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

    /// <summary>Sacrifices one Food and resolves the resulting tokens before applying Extruder's counter.</summary>
    private bool TryVendingExtruderActivation(Seat caster, Permanent target, Permanent? altar)
    {
        GoldfishPlayer player = caster.Player;
        int food = player.ResourceTokenCount(GoldfishTokenType.Food);
        int clues = player.ResourceTokenCount(GoldfishTokenType.Clue);
        int treasure = player.ResourceTokenCount(GoldfishTokenType.Treasure);
        if (!player.TrySacrificeTokens(GoldfishTokenType.Food, 1) || player.Driver.Finished)
        {
            return false;
        }

        // Replacement tokens are created by sacrifice triggers, before the activation resolves.
        StackPilot?.FinishModelAction();
        if (Finished || caster.Loss is not null)
        {
            return false;
        }

        bool produced = player.ResourceTokenCount(GoldfishTokenType.Food) == food
            && player.ResourceTokenCount(GoldfishTokenType.Clue) == clues + 1
            && player.ResourceTokenCount(GoldfishTokenType.Treasure) == treasure + 1;
        if (produced && altar is { Removed: false } && !player.StackAltarCombo)
        {
            foreach (Seat opponent in Seats)
            {
                if (opponent.Player != player && opponent.Loss is null)
                {
                    opponent.Player.MillFromTop(3, caster.Position);
                }
            }
        }

        // Vending's trigger resolves before the Extruder activation that paid its cost.
        if (!target.Removed && target.Creature)
        {
            GoldfishEffects.AddPowerCounters(player, target, 1);
            StackPilot?.FinishModelAction();
        }

        return produced;
    }
}
