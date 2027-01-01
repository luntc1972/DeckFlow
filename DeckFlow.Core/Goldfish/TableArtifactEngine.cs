using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Connects validated artifact engines to finite table payoffs.</summary>
internal sealed partial class TableGame
{
    private const string LonisName = "Lonis, Genetics Expert";
    private const string ExtruderName = "Extruder";
    private const string ManufactorName = "Academy Manufactor";
    private const string BallistaName = "Walking Ballista";
    private const string AltarName = "Altar of the Brood";

    private static readonly Regex UnresolvedMill = new(
        @"\b(?:graveyard from (?:anywhere|[^.\n]*library)|would be put into [^.\n]*graveyard|is milled|are milled)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Lists the supported finishers available for a recognized artifact combo.</summary>
    internal static IEnumerable<string> ArtifactEnginePayoffs(GoldfishCombo combo, IReadOnlyList<GoldfishCard> cards)
    {
        bool lonis = combo.CardNames.Count == 2 && combo.CardNames.Contains(LonisName, StringComparer.OrdinalIgnoreCase)
            && combo.CardNames.Contains(ExtruderName, StringComparer.OrdinalIgnoreCase) && cards.Any(IsLonis);
        bool vending = IsVendingExtruderLoop(combo) && cards.Any(IsNativeVendingMachine) && cards.Any(IsNativeManufactor);
        if ((!lonis && !vending) || !cards.Any(IsExtruder))
        {
            yield break;
        }

        if (cards.Any(IsWalkingBallista))
        {
            yield return BallistaName;
        }

        if (cards.Any(IsMillAltar))
        {
            yield return AltarName;
        }
    }

    /// <summary>Checks that the card has the creature type and printed triggers required by the Lonis engine.</summary>
    private static bool IsLonis(GoldfishCard card) => card.Name == LonisName && card.IsCreature
        && HasOracleLine(card, "Whenever one or more +1/+1 counters are put on Lonis, investigate that many times.")
        && HasOracleLine(card, "Whenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.");

    /// <summary>Checks the artifact creature and sacrifice ability required by the Extruder engine.</summary>
    private static bool IsExtruder(GoldfishCard card) => card.Name == ExtruderName && card.IsCreature
        && card.Types.HasFlag(CardType.Artifact) && HasOracleLine(card, "Sacrifice an artifact: Put a +1/+1 counter on target creature.");

    /// <summary>Identifies Altar of the Brood by its artifact type and exact milling ability.</summary>
    private static bool IsMillAltar(GoldfishCard card) => card.Name == AltarName && card.Types.HasFlag(CardType.Artifact)
        && HasOracleLine(card, "Whenever another permanent you control enters, each opponent mills a card.");

    /// <summary>Requires a live Extruder that entered this turn or survived after paying Echo.</summary>
    private bool IsUsableExtruder(Permanent piece) => piece.Creature && !piece.Removed && IsExtruder(piece.Card)
        && (piece.Entered == Turn || piece.EchoPaid);

    /// <summary>Tries the bounded Lonis and Extruder loop with its supported finishers.</summary>
    private bool TryLonisExtruderPayoff(Seat caster, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || caster.Loss is not null || !caster.MainPhase || Finished
            || _queue.IsResolving)
        {
            return false;
        }

        Permanent? lonis = player.Board.Find(piece => piece.Creature && !piece.Removed && IsLonis(piece.Card));
        Permanent? extruder = player.Board.Find(IsUsableExtruder);
        bool mill = payoff == AltarName;
        Permanent? converter = player.Board.Find(piece => !piece.Removed && (mill ? IsMillAltar(piece.Card) : IsWalkingBallista(piece.Card)));
        if (lonis is null || extruder is null || converter is null || ExtruderSeed(player) is not { } seed)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        int count = 0;
        int required = 0;
        if (mill ? !CanMillTable(caster)
            : !FindBallistaShots(caster, converter, shots, out count, out required, checkCounters: false))
        {
            return false;
        }

        caster.RecordCatalogAttempt();
        if (!ResolveComboPieces(caster, [], [lonis, extruder, converter], []) || Finished
            || !player.Board.Contains(lonis) || !player.Board.Contains(extruder) || !player.Board.Contains(converter))
        {
            return true;
        }

        if (mill ? !CanMillTable(caster)
            : !FindBallistaShots(caster, converter, shots, out count, out required, checkCounters: false))
        {
            return true;
        }

        // Extruder can sacrifice any artifact. Only a Clue also triggers Lonis's payoff counter.
        if (seed != GoldfishTokenType.Clue)
        {
            if (!player.TrySacrificeTokens(seed, 1))
            {
                return true;
            }

            StackPilot?.FinishModelAction();
            if (Finished || caster.Loss is not null || !player.Board.Contains(lonis))
            {
                return true;
            }
        }

        using var altarMill = player.ReplayAltarMill(mill);
        // A paid activation must still resolve if its sacrifice triggers emptied the last library.
        int iterations = mill ? Math.Max(1, RemainingOpponentCards(caster)) : required + (seed == GoldfishTokenType.Clue ? 0 : 1);
        for (int i = 0; i < iterations && !Finished && caster.Loss is null; i++)
        {
            if (i > 0 || seed == GoldfishTokenType.Clue)
            {
                if (player.Clues == 0 || !player.Board.Contains(lonis) || !player.Board.Contains(extruder) || !player.Board.Contains(converter)
                    || (mill ? RemainingOpponentCards(caster) == 0 : converter.PowerCounters >= required))
                {
                    break;
                }

                player.Clues--;
                player.QueueTrigger(Trigger.ClueSacrificed, tokenType: GoldfishTokenType.Clue, skipSource: lonis);
                GoldfishEffects.AddPowerCounters(player, mill ? extruder : converter, 1);
            }

            int made = player.CounterAmount(lonis.Card, 1);
            GoldfishEffects.AddPowerCounters(player, lonis, 1, notify: false);
            player.MakeTokens(GoldfishTokenType.Clue, made);
            // The first investigation still resolves if Altar left during the sacrifice triggers.
            if (mill && player.Board.Contains(converter))
            {
                foreach (Seat opponent in Seats)
                {
                    if (opponent != caster && opponent.Loss is null)
                    {
                        opponent.Player.MillFromTop(made, caster.Position);
                    }
                }
            }

            _queue.Resolve();
            StackPilot?.FinishModelAction();
        }

        if (!mill && !Finished && caster.Loss is null && player.Board.Contains(converter)
            && FindBallistaShots(caster, converter, shots, out count, out required))
        {
            ResolveBallistaShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

    private static GoldfishTokenType? ExtruderSeed(GoldfishPlayer player)
    {
        ReadOnlySpan<GoldfishTokenType> choices =
            [GoldfishTokenType.Clue, GoldfishTokenType.Blood, GoldfishTokenType.Food, GoldfishTokenType.Treasure];
        foreach (var type in choices)
        {
            if (player.ResourceTokenCount(type) > 0)
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>Returns the largest remaining library among the player's living opponents.</summary>
    private int RemainingOpponentCards(Seat caster)
    {
        int remaining = 0;
        foreach (Seat opponent in Seats)
        {
            if (opponent != caster && opponent.Loss is null)
            {
                remaining = Math.Max(remaining, opponent.Player.Library.Length);
            }
        }

        return remaining;
    }

    // The fast path only needs to exclude effects that can change this mill sequence.
    // Evasion still triggers normally. A copy ability needs both a legal target and mana.
    private static bool IsSafeDuringMill(GoldfishPlayer controller, Permanent piece, ReadOnlySpan<char> line)
    {
        if (line is "Whenever you sacrifice a Clue, " + GoldfishOracle.MarthaClueEvasion + ".")
        {
            return piece.Card.Effects.Any(effect => effect.Kind == EffectKind.MarthaClueEvasion);
        }

        return piece.Card.IsLand && piece.Tapped
            && line is "{4}{U}: This land becomes a copy of target creature you control until end of turn, except it isn't legendary and it's a Robot artifact in addition to its other types."
            && !controller.Board.Exists(other => other.Creature && !other.Removed)
            && controller.Mana.Available == 0;
    }

    /// <summary>Checks whether the modeled loop can safely empty the opposing libraries.</summary>
    private bool CanMillTable(Seat caster, Permanent? modeledReplacement = null)
    {
        if (caster.Player.Board.Count(piece => !piece.Removed && IsMillAltar(piece.Card)) > 1)
        {
            return false;
        }

        bool anyCards = false;
        foreach (Seat seat in Seats)
        {
            if (seat.Loss is not null)
            {
                continue;
            }

            if (seat.Player.Board.Any(piece => (piece != modeledReplacement && HasUnresolvedFinishEffect(piece, seat != caster, millController: seat.Player))
                || UnresolvedMill.IsMatch(piece.Card.OracleText)))
            {
                return false;
            }

            if (seat == caster)
            {
                continue;
            }

            if (seat.Player.Hand.Any(id => HasUnresolvedFinishResponse(seat.Player.Card(id))
                || UnresolvedMill.IsMatch(seat.Player.Card(id).OracleText)))
            {
                return false;
            }

            foreach (int id in seat.Player.Library)
            {
                if (UnresolvedMill.IsMatch(seat.Player.Card(id).OracleText))
                {
                    return false;
                }

                anyCards = true;
            }
        }

        return anyCards;
    }
}
