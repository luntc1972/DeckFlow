using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Replays a Food-to-Treasure replacement and artifact sacrifice loop.</summary>
internal sealed partial class TableGame
{
    private static bool CreatesTreasureFromFood(GoldfishCard card) =>
        card.Types.HasFlag(CardType.Artifact)
        && card.Effects.Any(effect => effect.Kind == EffectKind.Treasure && effect.Trigger == Trigger.TokenSacrificed
            && effect.MinimumCharge == 0 && effect.TokenType == GoldfishTokenType.Food && effect.Amount == 1 && effect.TokensEnterTapped);

    /// <summary>Attempts the finite artifact loop with the mill or damage payoff.</summary>
    private bool TryResourceCounters(Seat caster, GoldfishComboPolicy.Loop loop, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || caster.Loss is not null || !caster.MainPhase || Finished || _queue.IsResolving
            || !_queue.HasRoom || player.ResourceTokenCount(GoldfishTokenType.Food) == 0)
        {
            return false;
        }

        Permanent? treasureSource = player.Board.Find(piece => !piece.Removed && loop.Accepts(1, piece.Card) && CreatesTreasureFromFood(piece.Card));
        Permanent? expander = player.Board.Find(piece => !piece.Removed && loop.Accepts(2, piece.Card) && ExpandsResources(piece.Card));
        Permanent? sacrificeSource = player.Board.Find(piece => IsUsableSacrificeSource(piece) && loop.Accepts(0, piece.Card));
        var millSource = FindEntryMill(player, payoff);
        bool mill = millSource is not null;
        Permanent? converter = millSource ?? FindCounterPayoff(player, payoff);
        if (treasureSource is null || expander is null || sacrificeSource is null || converter is null)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        int required = 0;
        if (mill ? !CanMillTable(caster, modeledReplacement: expander)
            : !FindCounterShots(caster, converter, shots, out _, out required, checkCounters: false, modeledReplacement: expander)
                || required <= converter.PowerCounters)
        {
            return false;
        }

        // Each paid activation can create three permanents or add one counter before any bonuses.
        int iterations = mill ? (RemainingOpponentCards(caster) + 2) / 3 : required - converter.PowerCounters;
        List<Permanent> pieces = [treasureSource, expander, sacrificeSource, converter];
        Permanent target = mill ? sacrificeSource : converter;
        using var entryMill = player.ReplayEntryMill(mill, stackTokens: StackPilot is { UseCardModels: true });
        for (int iteration = 0; iteration < iterations && _queue.HasRoom; iteration++)
        {
            if (Finished || caster.Loss is not null || pieces.Any(piece => piece.Removed)
                || (mill ? !CanMillTable(caster, modeledReplacement: expander) : converter.PowerCounters >= required))
            {
                break;
            }

            caster.RecordCatalogAttempt();
            if (!ResolveComboPieces(caster, [], pieces, []) || Finished || caster.Loss is not null
                || !TryFoodCountersActivation(caster, target, mill ? converter : null))
            {
                break;
            }
        }

        if (!mill && !Finished && caster.Loss is null && !converter.Removed && !expander.Removed
            && FindCounterShots(caster, converter, shots, out int count, out _, modeledReplacement: expander)
            && ResolveComboPieces(caster, [], [converter], []) && !converter.Removed && !expander.Removed
            && FindCounterShots(caster, converter, shots, out count, out required, modeledReplacement: expander))
        {
            ResolveCounterShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

    /// <summary>Sacrifices one Food and resolves the resulting tokens before applying the counter.</summary>
    private bool TryFoodCountersActivation(Seat caster, Permanent target, Permanent? millSource)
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
        if (produced && millSource is { Removed: false } && !player.StackEntryMill)
        {
            foreach (Seat opponent in Seats)
            {
                if (opponent.Player != player && opponent.Loss is null)
                {
                    opponent.Player.MillFromTop(3, caster.Position);
                }
            }
        }

        // The token trigger resolves before the activation that paid its cost.
        if (!target.Removed && target.Creature)
        {
            GoldfishEffects.AddPowerCounters(player, target, 1);
            StackPilot?.FinishModelAction();
        }

        return produced;
    }
}
