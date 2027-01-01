using System.Globalization;
using System.Text;

namespace DeckFlow.Core.Goldfish;

/// <summary>Formats a four-deck simulation for a player.</summary>
public static class GoldfishTableReportText
{
    private const int MaximumExamples = 3;
    private const int MaximumComboPieces = 4;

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
            if (seat.WalkingBallistaWins > 0)
            {
                text.AppendLine(Invariant($"Walking Ballista closed {seat.WalkingBallistaWins} of these wins with counter damage."));
            }

            text.AppendLine($"Losses by cause: {(seat.Losses.Count == 0 ? "none" : string.Join("; ", seat.Losses.Select(DescribeLoss)))}.");
            text.AppendLine(Invariant($"Per game: {seat.SpellsCountered:0.00} spells countered, {seat.CounterspellsUsed:0.00} counterspells used, ") +
                Invariant($"{seat.CommanderRemovals:0.00} commander removals, {seat.SweepersCast:0.00} sweepers cast, ") +
                Invariant($"{seat.SweepersSuffered:0.00} sweepers suffered, {seat.CombosStopped:0.00} of this deck's combo attempts stopped by opponents."));
            if (seat.PrecombatCommanderRemovalAttempts > 0 || seat.CoreRemovalCounterspellsUsed > 0
                || seat.CoreRemovalHeroicInterventionsUsed > 0)
            {
                text.AppendLine(Invariant($"Per game, {seat.PrecombatCommanderRemovalAttempts:0.000} precombat removal attempts against this deck's commander. ") +
                    Invariant($"This deck spent {seat.CoreRemovalCounterspellsUsed:0.000} counterspells and ") +
                    Invariant($"{seat.CoreRemovalHeroicInterventionsUsed:0.000} permanent protection spells defending commanders or combo pieces per game."));
            }

            text.AppendLine(Invariant($"Nonland cards fully read: {seat.ReadShare:0.0%}."));
            if (seat.ApproximateCoverage is { } coverage)
            {
                foreach (string line in coverage.ApproximateLines())
                {
                    text.AppendLine(line);
                }
            }
            text.AppendLine($"Unread cards: {(seat.UnmodelledCards.Count == 0 ? "none" : string.Join(", ", seat.UnmodelledCards))}.");

            if (seat.Explanation is { } explanation)
            {
                AppendExplanation(text, explanation);
            }
        }

        text.AppendLine();
        text.AppendLine("### Limits");
        text.AppendLine("No politics, deals, grudges, or holding creatures back for defense.");
        text.AppendLine("The table applies supported casting restrictions and accounts for deathtouch in combat.");
        text.AppendLine("Trampling attackers can deal excess damage to the defending player. " +
            "Graveyard recursion, extra turns, extra combats, first strike and double strike are outside the table model.");
        text.AppendLine("Pilots can use instant removal before an eligible commander with an attack trigger attacks.");
        text.AppendLine("Targeted removal of a commander or modeled combo piece can draw an affordable counterspell or a spell that protects permanents.");
        text.AppendLine("The table plays River's Rebuke-style nonland bounce and both modes of Cyclonic Rift. " +
            "X sweepers and color-limited removal are outside the table model.");
        text.AppendLine("Removal effects from permanent abilities and triggers are outside the table model.");
        text.AppendLine("Counterspells are cast for mana, with any cost reductions. Only card text covered by the simulator or AI readings is played.");
        text.AppendLine("Catalog combos check their required pieces and mana. " +
            "Modeled artifact loops also check their starting resources, payoff, and available removal responses.");
        if (report.Threats is { } threats)
        {
            TableThreatReportText.Append(text, report.Seats, threats);
        }

        return text.ToString();
    }

    /// <summary>Describes table rules and the limits of the interaction model.</summary>
    private static void AppendExplanation(StringBuilder text, TableDeckExplanation explanation)
    {
        AppendExamples(text, "Plan cards", explanation.FinishCards, DescribeFinish,
            card => string.Join('\n', card.Contributions));
        AppendExamples(text, "Modeled catalog combos", explanation.ComboLines, DescribeCombo);
        AppendExamples(text, "Playable answers", explanation.InteractionCards.Where(card => card.Supported).ToArray(),
            card => $"{card.Name} ({card.Role})", card => card.Role);
        AppendExamples(text, "Answers outside the model", explanation.InteractionCards.Where(card => !card.Supported).ToArray(),
            card => $"{card.Name} ({card.Role})", card => card.Role);
    }

    /// <summary>Adds representative game outcomes to the multiplayer report.</summary>
    private static void AppendExamples<T>(StringBuilder text, string label, IReadOnlyList<T> entries,
        Func<T, string> describe, Func<T, string>? role = null)
    {
        IEnumerable<T> examplesInOrder = entries;
        if (role is not null)
        {
            T[] firstOfEachRole = entries.DistinctBy(role).ToArray();
            examplesInOrder = firstOfEachRole.Concat(entries.Except(firstOfEachRole));
        }

        string examples = entries.Count == 0
            ? ""
            : $" include {string.Join(" · ", examplesInOrder.Take(MaximumExamples).Select(describe))}";
        text.AppendLine($"{label} ({entries.Count}){examples}.");
    }

    /// <summary>Describes the cause and timing of a game’s finish.</summary>
    private static string DescribeFinish(TableDeckExplanation.FinishCard card)
    {
        string? reading = card.ReadingStatus switch
        {
            GoldfishCardStatus.Partial => "partly read",
            GoldfishCardStatus.None => "unread",
            _ => null,
        };
        string details = string.Join(", ", reading is null ? card.Contributions : card.Contributions.Append(reading));
        return details.Length == 0 ? card.Name : $"{card.Name} ({details})";
    }

    /// <summary>Names the pieces credited with a combo finish.</summary>
    private static string DescribeCombo(IReadOnlyList<string> pieces)
    {
        string names = string.Join(" + ", pieces.Take(MaximumComboPieces));
        return pieces.Count > MaximumComboPieces ? $"{names} + {pieces.Count - MaximumComboPieces} more" : names;
    }

    /// <summary>Formats the value independently of the machine’s locale.</summary>
    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Describes how the seat was eliminated.</summary>
    private static string DescribeLoss(TableLoss loss)
    {
        string cause = loss.Cause switch
        {
            TableLossCause.CommanderDamage => "commander damage",
            TableLossCause.OwnLifePayment => "own life payment",
            TableLossCause.SelfDamage => "damage from own source",
            TableLossCause.EmptyLibrary => "empty library",
            _ => loss.Cause.ToString().ToLowerInvariant(),
        };
        string source = loss.ResponsibleSeat is int seat ? $" from deck {seat + 1}" : "";
        return $"{loss.Count} {cause}{source}";
    }
}
