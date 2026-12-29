using System.Globalization;
using System.Text;

namespace DeckFlow.Core.Goldfish;

/// <summary>Formats a four-deck simulation for a player.</summary>
public static class GoldfishTableReportText
{
    /// <summary>Returns the table summary, results by deck, and simulation limits.</summary>
    public static string Format(TableReport report)
    {
        var text = new StringBuilder();
        text.AppendLine("## Four-deck goldfish");
        text.AppendLine("Experimental: many cards are only partly simulated, so treat these win rates as rough.");
        text.AppendLine();
        text.AppendLine(Invariant($"Games: {report.Games}. Seed: {report.Seed}."));
        text.AppendLine(Invariant($"Games with no result: {report.NoResultShare:0.0%}. Median final round: {report.MedianFinalRound:0.#}."));
        foreach (string note in report.Notes)
        {
            text.AppendLine(note);
        }

        if (report.Seats.Any(seat => seat.Scenarios is not null))
        {
            text.AppendLine("Scenarios use low amounts for all four decks, then high amounts for all four decks.");
            text.AppendLine(GoldfishScenarios.Caveat);
        }

        foreach (var seat in report.Seats)
        {
            text.AppendLine();
            text.AppendLine($"### Deck {seat.Position}: {seat.Name}");
            text.AppendLine(Invariant($"Win rate: {seat.WinRate:0.0%} ({seat.Wins} wins, 95% interval ") +
                Invariant($"{seat.WinRateLower95:0.0%}–{seat.WinRateUpper95:0.0%})."));
            if (seat.Scenarios is { } scenarios)
            {
                text.AppendLine(scenarios.Summary);
            }

            text.AppendLine(seat.MedianWinTurn is double median
                ? Invariant($"Median win round: {median:0.#} (first and third quartiles: {seat.FirstQuartileWinTurn:0.#}, {seat.ThirdQuartileWinTurn:0.#}).")
                : "Median win round and quartiles: no wins.");
            double comboWins = Math.Round(seat.ComboWins * report.Games);
            text.AppendLine(Invariant($"Wins by method: {comboWins} combo, {seat.CombatWins} combat or poison, ") +
                Invariant($"{seat.CommanderDamageWins} commander damage, {seat.DrainWins} drain, {seat.OutlastedWins} last deck standing."));
            text.AppendLine($"Losses by cause: {(seat.Losses.Count == 0 ? "none" : string.Join("; ", seat.Losses.Select(DescribeLoss)))}.");
            text.AppendLine(Invariant($"Per game: {seat.SpellsCountered:0.00} spells countered, {seat.CounterspellsUsed:0.00} counterspells used, ") +
                Invariant($"{seat.CommanderRemovals:0.00} commander removals, {seat.SweepersCast:0.00} sweepers cast, ") +
                Invariant($"{seat.SweepersSuffered:0.00} sweepers suffered, {seat.CombosStopped:0.00} of this deck's combo attempts stopped by opponents."));
            text.AppendLine(Invariant($"Nonland cards fully read: {seat.ReadShare:0.0%}."));
            if (seat.ApproximateCoverage is { } coverage)
            {
                foreach (string line in coverage.ApproximateLines())
                {
                    text.AppendLine(line);
                }
            }
            text.AppendLine($"Unread cards: {(seat.UnmodelledCards.Count == 0 ? "none" : string.Join(", ", seat.UnmodelledCards))}.");
        }

        text.AppendLine();
        text.AppendLine("### Limits");
        text.AppendLine("No politics, deals, grudges, holding creatures back for defense, or answers to answers.");
        text.AppendLine("No stax, graveyard recursion, extra turns, extra combats, first strike, double strike, deathtouch, trample, or indestructible.");
        text.AppendLine("The table plays River's Rebuke-style nonland bounce. Other bounce, X sweepers, and color-limited removal are unsupported.");
        text.AppendLine("Removal triggers and abilities on permanents do nothing.");
        text.AppendLine("Counterspells are cast for mana, with any cost reductions. Only card text covered by the simulator or AI readings is played.");
        text.AppendLine("Combos only require having and paying for the pieces. All decks follow the same simple play rules, " +
            "which undervalue decks that need careful play.");
        if (report.Threats is { } threats)
        {
            TableThreatReportText.Append(text, report.Seats, threats);
        }

        return text.ToString();
    }

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    private static string DescribeLoss(TableLoss loss)
    {
        string cause = loss.Cause switch
        {
            TableLossCause.CommanderDamage => "commander damage",
            TableLossCause.OwnLifePayment => "own life payment",
            TableLossCause.EmptyLibrary => "empty library",
            _ => loss.Cause.ToString().ToLowerInvariant(),
        };
        string source = loss.ResponsibleSeat is int seat ? $" from deck {seat + 1}" : "";
        return $"{loss.Count} {cause}{source}";
    }
}
