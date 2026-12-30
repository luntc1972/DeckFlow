using System.Text;
using static System.FormattableString;

namespace DeckFlow.Core.Goldfish;

/// <summary>Formats the table threat confirmation results for the textual report.</summary>
internal static class TableThreatReportText
{
    /// <summary>Appends the seat-by-seat threat and counterfactual outcome summaries.</summary>
    internal static void Append(StringBuilder text, IReadOnlyList<SeatResult> seats, IReadOnlyList<TableThreatSeat> threats)
    {
        for (int seat = 0; seat < seats.Count; seat++)
        {
            var results = threats[seat];
            text.AppendLine();
            text.AppendLine($"### Cards that beat deck {seats[seat].Position} ({seats[seat].Name})");
            if (results.Confirmed.Count == 0)
            {
                text.AppendLine("No opposing card clearly stands out.");

                if (results.StepOneWinRate < 0.05)
                {
                    text.AppendLine("This deck wins too rarely here for such a cost to show.");
                }
            }

            foreach (var card in results.Confirmed)
            {
                AppendCard(text, seats[card.Owner - 1], card);
            }

            if (results.NotEnoughGames > 0)
            {
                text.AppendLine($"Not enough games to check every flagged card. Cards left unchecked: {results.NotEnoughGames}.");
            }
        }

        text.AppendLine();
        text.AppendLine("Early means among the first cards a deck draws: its opening hand or its next six draws. In the comparison games the opposing card is placed in one of those six draws, or below them for late. The list holds for these four decks only.");
        text.AppendLine("Opposing cards that could not be checked, by deck:");
        for (int seat = 0; seat < seats.Count; seat++)
        {
            var excluded = threats[seat].Exclusions;
            text.AppendLine($"- Deck {seats[seat].Position} ({seats[seat].Name}): {excluded.Unread} with no effects the simulator can compare (counterspells included), " +
                $"{excluded.Repeated} with more than one copy, {excluded.Commander} listed as commanders.");
        }

        text.AppendLine("Lands are not checked.");
        if (threats.Any(seat => seat.Confirmed.Any(card => card.Simplified || card.OwnCards.Any(own => own.Simplified))))
        {
            text.AppendLine("Results for simplified cards rest on estimated values.");
        }

        text.AppendLine("A missing name does not prove a card is safe.");
        text.AppendLine($"Of the flagged cards, {threats.Sum(seat => seat.Dropped)} did not hold up in the fresh games.");
        text.AppendLine("A card can also hurt by helping a third player.");
        text.AppendLine("A card that goes with a larger cost is not a bad card; the opposing card takes more away from those games.");
    }

    /// <summary>Includes the simplified-card label when the reading warrants it.</summary>
    private static string CardName(string name, bool simplified) => simplified ? $"{name} (simplified card)" : name;

    /// <summary>Adds one confirmed threat and its paired statistics to the text report.</summary>
    private static void AppendCard(StringBuilder text, SeatResult owner, TableConfirmedThreat card)
    {
        text.AppendLine(Invariant($"- {CardName(card.CardName, card.Simplified)} (deck {owner.Position}, {owner.Name}) costs {card.Loss * 100:0.0} points ") +
            Invariant($"of win rate, plus or minus {card.Margin * 100:0.0}. Win rate: {card.EarlyWinRate:0.0%} with it early, ") +
            Invariant($"{card.OtherWinRate:0.0%} with it late."));

        if (card.OwnCards.Count == 0)
        {
            text.AppendLine("  No card of yours clearly stands out.");
        }

        foreach (var own in card.OwnCards)
        {
            var direction = own.Difference < 0 ? "larger" : "smaller";
            text.AppendLine(Invariant($"  - Games with {CardName(own.CardName, own.Simplified)} early go with a cost {Math.Abs(own.Difference) * 100:0.0} points {direction}, ") +
                Invariant($"plus or minus {own.Margin * 100:0.0}. Win rate with both cards early: {own.EarlyWinRate:0.0%}."));
        }
    }
}
