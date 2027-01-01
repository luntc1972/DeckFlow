using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Implements bounded counter doubling funded by token mana.</summary>
internal sealed partial class TableGame
{
    private static readonly Regex UnresolvedDoublingLoopEffect = new(
        @"\b(?:triggers an additional time|(?:when|whenever)\b[^.,\n]*\b(?:counters?|artifacts?|tokens?|permanents?)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool DoublesCounters(GoldfishCard card) => card.IsCreature && DoublingCost(card) is not null;

    // Repeated payments can only spend Treasures or green token mana in this proof.
    private static Cost? DoublingCost(GoldfishCard card)
    {
        foreach (var effect in card.Effects)
        {
            if (effect is
                {
                    Kind: EffectKind.DoubleCreatureCounters, Trigger: Trigger.Activation, MinimumCharge: 0,
                    ActivationCost: { IsPayable: true, HasX: false, Life: 0 } cost, ActivationTaps: false,
                } && cost.Generic + cost.Symbols.Count > 0
                && cost.Symbols.All(symbol => symbol is { Colors: ManaColor.Green, GenericAlternative: 0 }))
            {
                return cost;
            }
        }
        return null;
    }

    /// <summary>Require the relevant live resource capability before projecting repeat activations.</summary>
    private static bool IsCounterFuel(GoldfishCard card, bool expand) => card.IsCreature && (expand
        ? ExpandsResources(card)
        : card.Effects.Any(effect => effect is
        {
            Kind: EffectKind.GrantTokenMana, TokenTapColor: ManaColor.Green, Trigger: Trigger.Continuous, MinimumCharge: 0,
        }));

    /// <summary>Attempts to pay for and replay a funded counter doubling loop.</summary>
    private bool TryCounterDoubling(Seat caster, GoldfishComboPolicy.Loop loop, string payoff)
    {
        if (caster != _active || !caster.MainPhase || caster.Loss is not null || Finished || _queue.IsResolving)
        {
            return false;
        }

        GoldfishPlayer player = caster.Player;
        bool expand = loop.UseTreasures;
        var millSource = FindEntryMill(player, payoff);
        bool mill = millSource is not null;
        Permanent? doubler = player.Board.Find(piece => !piece.Removed && piece.Creature && loop.Accepts(0, piece.Card) && DoublesCounters(piece.Card));
        Permanent? investigator = player.Board.Find(piece => !piece.Removed && piece.Creature && loop.Accepts(1, piece.Card) && InvestigatesForCounters(piece.Card));
        Permanent? fuel = player.Board.Find(piece => !piece.Removed && piece.Creature && loop.Accepts(2, piece.Card) && IsCounterFuel(piece.Card, expand));
        Permanent? converter = millSource ?? FindCounterPayoff(player, payoff);
        if (doubler is null || investigator is null || fuel is null || converter is null)
        {
            return false;
        }

        Cost cost = DoublingCost(doubler.Card)!;
        int payment = cost.Generic + cost.Symbols.Count;
        List<Permanent> pieces = [doubler, investigator, fuel, converter];
        Permanent? replacement = expand ? fuel : null;
        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!PlanDoublingLoop(caster, pieces, mill, replacement, payment, shots, out _)
            || !player.Mana.Pay(cost))
        {
            return false;
        }

        caster.RecordCatalogAttempt();
        if (!ResolveComboPieces(caster, [], pieces, []) || Finished || caster.Loss is not null
            || pieces.Any(piece => piece.Removed || !player.Board.Contains(piece))
            || !PlanDoublingLoop(caster, pieces, mill, replacement, payment, shots, out int rounds))
        {
            return true;
        }

        using var entryMill = player.ReplayEntryMill(mill);
        for (int round = 0; round < rounds; round++)
        {
            if (round > 0 && expand)
            {
                player.SetTokenCount(GoldfishTokenType.Treasure, player.TokenCount(GoldfishTokenType.Treasure) - payment);
                player.TreasurePaymentCommitted(payment);
            }
            else if (round > 0 && !TapFreshDoublingClues(player, payment))
            {
                break;
            }

            int made = investigator.PowerCounters;
            foreach (Permanent creature in player.Board)
            {
                if (IsCounteredDoublingCreature(creature))
                {
                    GoldfishEffects.AddPowerCounters(player, creature, creature.PowerCounters, notify: creature != investigator);
                }
            }

            player.MakeTokens(GoldfishTokenType.Clue, made);
            if (mill)
            {
                foreach (Seat opponent in Seats)
                {
                    if (opponent != caster && opponent.Loss is null)
                    {
                        long copies = (long)made * (expand ? 3 : 1);
                        opponent.Player.MillFromTop((int)Math.Min(copies, opponent.Player.Library.Length), caster.Position);
                    }
                }
            }

            _queue.Resolve();
            StackPilot?.FinishModelAction();
            if (StackPilot is not null && !ComboIntact(caster, pieces, []))
            {
                return true;
            }
        }

        if (!mill && !Finished
            && FindCounterShots(caster, converter, shots, out int count, out int required, modeledReplacement: replacement))
        {
            ResolveCounterShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

    /// <summary>Taps the newly made eligible Clues that fund the next activation with a granted mana ability.</summary>
    private static bool TapFreshDoublingClues(GoldfishPlayer player, int payment)
    {
        if ((player.Mana.GrantedTokenColors & ManaColor.Green) == ManaColor.None)
        {
            return false;
        }

        var clues = new List<Permanent>(payment);
        // The last activation created enough fresh noncreature Clues.
        for (int index = player.Board.Count - 1; index >= 0 && clues.Count < payment; index--)
        {
            Permanent token = player.Board[index];
            if (token.ResourceToken == GoldfishTokenType.Clue && !token.Tapped && !token.Creature && !token.Removed)
            {
                clues.Add(token);
            }
        }

        if (clues.Count != payment)
        {
            return false;
        }

        foreach (Permanent clue in clues)
        {
            player.Tap(clue);
        }

        return true;
    }

    /// <summary>Computes the required number of safe doublings and verifies the chosen payoff.</summary>
    private bool PlanDoublingLoop(Seat caster, IReadOnlyList<Permanent> pieces, bool mill, Permanent? replacement, int payment,
        Span<LifeChange> shots, out int rounds)
    {
        rounds = 0;
        Permanent investigator = pieces[1];
        Permanent converter = pieces[3];
        if (investigator.PowerCounters < payment || (!mill && converter.PowerCounters <= 0)
            || Seats.Any(seat => seat.Loss is null && seat.Player.Board.Any(piece =>
                !piece.Removed && !pieces.Contains(piece) && HasUnresolvedDoublingEffect(piece.Card))))
        {
            return false;
        }

        int required;
        if (mill)
        {
            if (!CanMillTable(caster, replacement))
            {
                return false;
            }

            required = RemainingOpponentCards(caster);
        }
        else if (!FindCounterShots(caster, converter, shots, out _, out required,
            checkCounters: false, modeledReplacement: replacement))
        {
            return false;
        }

        long factor = 1;
        long seed = mill ? investigator.PowerCounters : converter.PowerCounters;
        int tokensPerInvestigation = replacement is null ? 1 : 3;
        long investigationsNeeded = (required + (long)tokensPerInvestigation - 1) / tokensPerInvestigation;
        while (mill ? seed * (factor - 1) < investigationsNeeded : seed * factor < required)
        {
            rounds++;
            factor *= 2;
        }

        GoldfishPlayer player = caster.Player;
        long clues = investigator.PowerCounters * (factor - 1);
        return rounds > 0 && FitsDoublingTokens(player, GoldfishTokenType.Clue, clues)
            && (replacement is null || (FitsDoublingTokens(player, GoldfishTokenType.Food, clues)
                && FitsDoublingTokens(player, GoldfishTokenType.Treasure, clues)))
            && player.Board.All(piece => !IsCounteredDoublingCreature(piece) || FitsDoublingCounters(player, piece, factor));
    }

    /// <summary>Checks that the planned token production stays within the tracked count range.</summary>
    private static bool FitsDoublingTokens(GoldfishPlayer player, GoldfishTokenType type, long increase) =>
        player.TokenCount(type) + increase <= int.MaxValue;

    /// <summary>Identifies a live creature with a positive counter count to double.</summary>
    private static bool IsCounteredDoublingCreature(Permanent piece) =>
        !piece.Removed && piece.Creature && piece.PowerCounters > 0;

    /// <summary>Checks that the planned creature counters and power fit the modeled counter rules.</summary>
    private static bool FitsDoublingCounters(GoldfishPlayer player, Permanent piece, long factor)
    {
        long finalCounters = piece.PowerCounters * factor;
        long finalPower = piece.Power + finalCounters - piece.PowerCounters;
        long largestIncrease = finalCounters / 2;
        return finalCounters <= int.MaxValue && finalPower <= int.MaxValue
            && player.CounterAmount(piece.Card, (int)largestIncrease) == largestIncrease;
    }

    /// <summary>Detects extra triggers or replacements that can invalidate the bounded loop.</summary>
    private static bool HasUnresolvedDoublingEffect(GoldfishCard card) =>
        UnresolvedDoublingLoopEffect.IsMatch(card.OracleText) || card.Effects.Any(effect =>
            effect.Trigger is Trigger.TokenMade or Trigger.AnyTokenMade or Trigger.TokenBatchEntered or Trigger.TokenSacrificed or Trigger.ClueSacrificed);
}
