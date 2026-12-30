using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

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

    private static bool IsLonis(GoldfishCard card) => card.Name == LonisName && card.IsCreature
        && HasOracleLine(card, "Whenever one or more +1/+1 counters are put on Lonis, investigate that many times.")
        && HasOracleLine(card, "Whenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.");

    private static bool IsExtruder(GoldfishCard card) => card.Name == ExtruderName && card.IsCreature
        && card.Types.HasFlag(CardType.Artifact) && HasOracleLine(card, "Sacrifice an artifact: Put a +1/+1 counter on target creature.");

    private static bool IsMillAltar(GoldfishCard card) => card.Name == AltarName && card.Types.HasFlag(CardType.Artifact)
        && HasOracleLine(card, "Whenever another permanent you control enters, each opponent mills a card.");

    private bool IsUsableExtruder(Permanent piece) => piece.Creature && !piece.Removed && IsExtruder(piece.Card)
        && (piece.Entered == Turn || piece.Card.Effects.Any(effect => effect.Kind == GoldfishCard.EffectKind.Echo));

    private bool TryLonisExtruderPayoff(Seat caster, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || caster.Loss is not null || !caster.MainPhase || Finished
            || _queue.IsResolving || player.TokenCount(GoldfishTokenType.Clue) == 0)
        {
            return false;
        }

        Permanent? lonis = player.Board.Find(piece => piece.Creature && !piece.Removed && IsLonis(piece.Card));
        Permanent? extruder = player.Board.Find(IsUsableExtruder);
        bool mill = payoff == AltarName;
        Permanent? converter = player.Board.Find(piece => !piece.Removed && (mill ? IsMillAltar(piece.Card) : IsWalkingBallista(piece.Card)));
        if (lonis is null || extruder is null || converter is null)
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

        using var altarMill = player.ReplayAltarMill(mill);
        int iterations = mill ? RemainingOpponentCards(caster) : required;
        for (int i = 0; i < iterations && !Finished && caster.Loss is null; i++)
        {
            int clues = player.TokenCount(GoldfishTokenType.Clue);
            if (clues == 0 || !player.Board.Contains(lonis) || !player.Board.Contains(extruder) || !player.Board.Contains(converter)
                || (mill ? RemainingOpponentCards(caster) == 0 : converter.PowerCounters >= required))
            {
                break;
            }

            player.SetTokenCount(GoldfishTokenType.Clue, clues - 1);
            player.QueueTrigger(Trigger.ClueSacrificed, tokenType: GoldfishTokenType.Clue, skipSource: lonis);
            GoldfishEffects.AddPowerCounters(player, mill ? extruder : converter, 1);

            int made = player.CounterAmount(lonis.Card, 1);
            GoldfishEffects.AddPowerCounters(player, lonis, 1, notify: false);
            player.MakeTokens(GoldfishTokenType.Clue, made);
            if (mill)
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
        }

        if (!mill && !Finished && caster.Loss is null && player.Board.Contains(converter)
            && FindBallistaShots(caster, converter, shots, out count, out required))
        {
            ResolveBallistaShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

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

            if (seat.Player.Board.Any(piece => (piece != modeledReplacement && HasUnresolvedFinishEffect(piece, seat != caster))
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
