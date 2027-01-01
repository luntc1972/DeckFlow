using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Implements the bounded Bristly Bill and Lonis artifact-engine finishes.</summary>
internal sealed partial class TableGame
{
    private const string BillName = "Bristly Bill, Spine Sower";
    private const string JaheiraName = "Jaheira, Friend of the Forest";
    private const int BillManaCost = 5;

    private static readonly Cost BillCost = new()
    {
        Generic = 3,
        Symbols = [new Symbol(ManaColor.Green), new Symbol(ManaColor.Green)],
    };

    private static readonly Regex UnresolvedBillLoopEffect = new(
        @"\b(?:triggers an additional time|(?:when|whenever)\b[^.,\n]*\b(?:counters?|artifacts?|tokens?|permanents?)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Recognizes the exact Bill and Lonis combo with either supported fuel card.</summary>
    internal static bool IsBillLonisLoop(GoldfishCombo combo) =>
        combo.CardNames.Count == 3 && combo.CardNames.Contains(BillName, StringComparer.OrdinalIgnoreCase)
        && combo.CardNames.Contains(LonisName, StringComparer.OrdinalIgnoreCase)
        && (UsesManufactor(combo) || combo.CardNames.Contains(JaheiraName, StringComparer.OrdinalIgnoreCase));

    /// <summary>Lists supported finishers when the deck contains the exact Bill and Lonis pieces.</summary>
    internal static IEnumerable<string> BillLonisPayoffs(GoldfishCombo combo, IReadOnlyList<GoldfishCard> cards)
    {
        if (!IsBillLonisLoop(combo) || !cards.Any(IsBill) || !cards.Any(IsLonis)
            || !cards.Any(card => IsBillFuel(card, UsesManufactor(combo))))
        {
            yield break;
        }

        foreach (string payoff in CounterDamagePayoffs(cards))
        {
            yield return payoff;
        }

        foreach (string payoff in EntryMillPayoffs(cards))
        {
            yield return payoff;
        }
    }

    /// <summary>Identifies the Bill and Lonis variant funded by Academy Manufactor.</summary>
    private static bool UsesManufactor(GoldfishCombo combo) =>
        combo.CardNames.Contains(ManufactorName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks Bristly Bill's creature type and exact counter-doubling activation.</summary>
    private static bool IsBill(GoldfishCard card) => card.Name == BillName && card.IsCreature
        && HasOracleLine(card, "{3}{G}{G}: Double the number of +1/+1 counters on each creature you control.");

    /// <summary>Recognizes the Academy Manufactor or Jaheira ability that funds repeat activations.</summary>
    private static bool IsBillFuel(GoldfishCard card, bool manufactor) => card.IsCreature && (
        manufactor ? card.Name == ManufactorName && card.Types.HasFlag(CardType.Artifact)
            && HasOracleLine(card, "If you would create a Clue, Food, or Treasure token, instead create one of each.")
        : card.Name == JaheiraName && HasOracleLine(card, "Tokens you control have \"{T}: Add {G}.\""));

    /// <summary>Attempts to pay for and replay a funded Bill and Lonis finish.</summary>
    private bool TryBillLonisPayoff(Seat caster, GoldfishCombo combo, string payoff)
    {
        if (caster != _active || !caster.MainPhase || caster.Loss is not null || Finished || _queue.IsResolving)
        {
            return false;
        }

        GoldfishPlayer player = caster.Player;
        bool manufactor = UsesManufactor(combo);
        var millSource = FindEntryMill(player, payoff);
        bool mill = millSource is not null;
        Permanent? bill = player.Board.Find(piece => !piece.Removed && piece.Creature && IsBill(piece.Card));
        Permanent? lonis = player.Board.Find(piece => !piece.Removed && piece.Creature && IsLonis(piece.Card));
        Permanent? fuel = player.Board.Find(piece => !piece.Removed && piece.Creature && IsBillFuel(piece.Card, manufactor));
        Permanent? converter = millSource ?? FindCounterPayoff(player, payoff);
        if (bill is null || lonis is null || fuel is null || converter is null)
        {
            return false;
        }

        List<Permanent> pieces = [bill, lonis, fuel, converter];
        Permanent? replacement = manufactor ? fuel : null;
        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        if (!PlanBillLoop(caster, pieces, mill, replacement, shots, out _)
            || !player.Mana.Pay(BillCost))
        {
            return false;
        }

        caster.RecordCatalogAttempt();
        if (!ResolveComboPieces(caster, [], pieces, []) || Finished || caster.Loss is not null
            || pieces.Any(piece => piece.Removed || !player.Board.Contains(piece))
            || !PlanBillLoop(caster, pieces, mill, replacement, shots, out int rounds))
        {
            return true;
        }

        bool nativeJaheira = !manufactor && fuel.Card.Effects.Any(effect => effect.Kind == EffectKind.TokenGreenMana);
        using var entryMill = player.ReplayEntryMill(mill);
        for (int round = 0; round < rounds; round++)
        {
            if (round > 0 && manufactor)
            {
                player.SetTokenCount(GoldfishTokenType.Treasure, player.TokenCount(GoldfishTokenType.Treasure) - BillManaCost);
                player.TreasurePaymentCommitted(BillManaCost);
            }
            else if (round > 0 && nativeJaheira && !TapFreshBillClues(player))
            {
                break;
            }

            int made = lonis.PowerCounters;
            foreach (Permanent creature in player.Board)
            {
                if (IsCounteredBillCreature(creature))
                {
                    GoldfishEffects.AddPowerCounters(player, creature, creature.PowerCounters, notify: creature != lonis);
                }
            }

            player.MakeTokens(GoldfishTokenType.Clue, made);
            if (manufactor && !fuel.Card.Effects.Any(effect => effect.Kind == EffectKind.ReplaceClueFoodTreasure))
            {
                player.MakeTokens(GoldfishTokenType.Food, made);
                player.MakeTokens(GoldfishTokenType.Treasure, made);
            }

            if (mill)
            {
                foreach (Seat opponent in Seats)
                {
                    if (opponent != caster && opponent.Loss is null)
                    {
                        long copies = (long)made * (manufactor ? 3 : 1);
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

    /// <summary>Taps the newly made eligible Clues that fund the next activation through Jaheira.</summary>
    private static bool TapFreshBillClues(GoldfishPlayer player)
    {
        if (!player.Mana.CanTapTokenMana)
        {
            return false;
        }

        var clues = new List<Permanent>(BillManaCost);
        // The last activation created at least five fresh noncreature Clues.
        for (int index = player.Board.Count - 1; index >= 0 && clues.Count < BillManaCost; index--)
        {
            Permanent token = player.Board[index];
            if (token.ResourceToken == GoldfishTokenType.Clue && !token.Tapped && !token.Creature && !token.Removed)
            {
                clues.Add(token);
            }
        }

        if (clues.Count != BillManaCost)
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
    private bool PlanBillLoop(Seat caster, IReadOnlyList<Permanent> pieces, bool mill, Permanent? replacement,
        Span<LifeChange> shots, out int rounds)
    {
        rounds = 0;
        Permanent lonis = pieces[1];
        Permanent converter = pieces[3];
        if (lonis.PowerCounters < BillManaCost || (!mill && converter.PowerCounters <= 0)
            || Seats.Any(seat => seat.Loss is null && seat.Player.Board.Any(piece =>
                !piece.Removed && !pieces.Contains(piece) && HasUnresolvedBillEffect(piece.Card))))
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
        long seed = mill ? lonis.PowerCounters : converter.PowerCounters;
        int tokensPerInvestigation = replacement is null ? 1 : 3;
        long investigationsNeeded = (required + (long)tokensPerInvestigation - 1) / tokensPerInvestigation;
        while (mill ? seed * (factor - 1) < investigationsNeeded : seed * factor < required)
        {
            rounds++;
            factor *= 2;
        }

        GoldfishPlayer player = caster.Player;
        long clues = lonis.PowerCounters * (factor - 1);
        return rounds > 0 && FitsBillTokens(player, GoldfishTokenType.Clue, clues)
            && (replacement is null || (FitsBillTokens(player, GoldfishTokenType.Food, clues)
                && FitsBillTokens(player, GoldfishTokenType.Treasure, clues)))
            && player.Board.All(piece => !IsCounteredBillCreature(piece) || FitsBillCounters(player, piece, factor));
    }

    /// <summary>Checks that the planned token production stays within the tracked count range.</summary>
    private static bool FitsBillTokens(GoldfishPlayer player, GoldfishTokenType type, long increase) =>
        player.TokenCount(type) + increase <= int.MaxValue;

    /// <summary>Identifies a live creature with a positive counter count that Bill can double.</summary>
    private static bool IsCounteredBillCreature(Permanent piece) =>
        !piece.Removed && piece.Creature && piece.PowerCounters > 0;

    /// <summary>Checks that the planned creature counters and power fit the modeled counter rules.</summary>
    private static bool FitsBillCounters(GoldfishPlayer player, Permanent piece, long factor)
    {
        long finalCounters = piece.PowerCounters * factor;
        long finalPower = piece.Power + finalCounters - piece.PowerCounters;
        long largestIncrease = finalCounters / 2;
        return finalCounters <= int.MaxValue && finalPower <= int.MaxValue
            && player.CounterAmount(piece.Card, (int)largestIncrease) == largestIncrease;
    }

    /// <summary>Detects extra triggers or replacements that can invalidate the bounded loop.</summary>
    private static bool HasUnresolvedBillEffect(GoldfishCard card) =>
        UnresolvedBillLoopEffect.IsMatch(card.OracleText) || card.Effects.Any(effect =>
            effect.Trigger is Trigger.TokenMade or Trigger.AnyTokenMade or Trigger.TokenBatchEntered or Trigger.TokenSacrificed or Trigger.ClueSacrificed);
}
