using System.Globalization;
using System.Text;

namespace DeckFlow.Core.Goldfish;

/// <summary>Formats simulation results as Markdown for a Commander player.</summary>
public static class GoldfishReportText
{
    /// <summary>Writes the pod results, solo clock, outcomes, and assumptions.</summary>
    public static string Format(GoldfishReport report, IReadOnlyList<GoldfishSkippedCombo> skippedCombos)
    {
        var text = new StringBuilder();
        GoldfishCoverage coverage = report.Coverage;
        var reasons = new List<string>();
        if (coverage.Share < GoldfishCoverage.ReliableShare)
        {
            reasons.Add(FormattableString.Invariant(
                $"Only {coverage.Share:P1} of nonland copies are fully read."));
        }

        if (coverage.IncompleteCommanders.Count > 0)
        {
            reasons.Add($"Commander text is incompletely read for {string.Join(", ", coverage.IncompleteCommanders)}.");
        }

        if (reasons.Count > 0)
        {
            text.AppendLine($"**Win rates are not reliable for this deck.** {string.Join(" ", reasons)}");
            text.AppendLine();
        }

        text.AppendLine("# Commander goldfish report");
        text.AppendLine();
        text.AppendLine("Each row shows your results against three simulated opponents. Your typical win turn counts only games you won. The table's clock is when the first opponent typically wins if you do nothing. For that clock, a game with no winner by turn 20 counts as turn 21.");
        text.AppendLine();
        if (report.RivalDelay != 0)
        {
            text.AppendLine(FormattableString.Invariant($"Rival win attempts delayed by {report.RivalDelay} turn(s)."));
            text.AppendLine();
        }

        AppendPodLine(text, report);

        const string soloByClock = "Solo games already won by the table's clock";
        var comparison = report.ReadingComparison;
        string winHeader = comparison is null ? "Win rate (95% interval)" : "Win rate with AI readings (95% interval)";
        text.Append($"| Bracket | Games | {winHeader} | Your typical win turn (middle half) | Table's clock |")
            .Append($" {soloByClock} | No winner by turn 20 |")
            .AppendLine(comparison is null ? "" : " Win rate without AI readings |");
        text.Append("| --- | ---: | ---: | ---: | ---: | ---: | ---: |").AppendLine(comparison is null ? "" : " ---: |");
        for (int index = 0; index < report.Pods.Count; index++)
        {
            var pod = report.Pods[index];
            var (lower, upper) = pod.WinRateInterval;
            text.Append(FormattableString.Invariant(
                $"| {pod.Bracket} | {pod.Games} | {pod.WinRate:0.0%} ({lower:0.0%}–{upper:0.0%}) | {WinTurns(pod)} |"));
            text.Append(FormattableString.Invariant($" {pod.PodClock:0.#} | {pod.SoloWinRateByPodClock:0.0%} | {pod.NoResultRate:0.0%} |"));
            text.AppendLine(comparison is null ? "" : FormattableString.Invariant($" {comparison.PodWinRatesWithoutReadings[index]:0.0%} |"));
        }

        AppendOpponentResults(text, report);

        if (report.PacePods.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("## Rival pace");
            text.AppendLine($"| Bracket | Rival delay (turns) | {winHeader} | Table's clock | {soloByClock} |");
            text.AppendLine("| --- | ---: | ---: | ---: | ---: |");
            foreach (var pod in report.PacePods)
            {
                var (lower, upper) = pod.WinRateInterval;
                text.Append(FormattableString.Invariant($"| {pod.Bracket} | {pod.RivalDelay} | {pod.WinRate:0.0%} ({lower:0.0%}–{upper:0.0%}) |"));
                text.AppendLine(FormattableString.Invariant($" {pod.PodClock:0.#} | {pod.SoloWinRateByPodClock:0.0%} |"));
            }
        }

        text.AppendLine();
        text.AppendLine("## Solo clock");
        text.AppendLine(FormattableString.Invariant(
            $"Against three opponents who do nothing, you won {report.Solo.WinRate:0.0%} of {report.Solo.Games} games. Typical win turn (middle half) — {WinTurns(report.Solo)}."));
        if (comparison is not null)
        {
            text.AppendLine(FormattableString.Invariant($"Solo win rate without AI readings — {comparison.SoloWinRateWithoutReadings:0.0%}."));
        }

        text.AppendLine();
        text.AppendLine("## What beat you");
        foreach (var pod in report.Pods)
        {
            var (rivalWin, lifeTotal) = pod.Losses;
            var (combo, combat, commanderDamage, drain) = pod.Wins;
            text.AppendLine(FormattableString.Invariant(
                $"- Bracket {pod.Bracket} — {rivalWin} losses to an opponent's win attempt and {lifeTotal} to your life total reaching zero. Your wins included {combo} by combo, {combat} by combat, {commanderDamage} by commander damage, and {drain} by direct damage or life loss."));
            text.AppendLine(FormattableString.Invariant(
                $"  Per game, opponents countered {pod.SpellsCountered:0.00} of your spells, removed your commander {pod.CommanderRemovals:0.00} times, swept the board {pod.SweepersTaken:0.00} times, and stopped {pod.WinAttemptsStopped:0.00} of your win attempts. You stopped {pod.RivalWinsStopped:0.00} of theirs."));
        }

        text.AppendLine();
        text.AppendLine("## Cards the simulator could not read");
        text.AppendLine(report.UnmodelledCardNames.Count == 0
            ? "None flagged."
            : string.Join(", ", report.UnmodelledCardNames));
        text.AppendLine();
        text.AppendLine("## Oracle text coverage");
        text.AppendLine(FormattableString.Invariant(
            $"Fully read nonland copies — {coverage.FullCopies}/{coverage.NonlandCopies} ({coverage.Share:P1})."));
        text.AppendLine($"Partial — {CardNames(coverage.PartialCards)}.");
        text.AppendLine($"None — {CardNames(coverage.NoneCards)}.");
        if (comparison is not null)
        {
            text.AppendLine($"Fully code-read nonland copies — {comparison.CodeReadFullCopies}.");
            text.AppendLine($"AI-read cards — {string.Join(", ", comparison.AiReadCards)}.");
            text.AppendLine();
            text.AppendLine("## AI readings in force");
            foreach (string description in comparison.AppliedReadings)
            {
                text.Append("- ").AppendLine(description);
            }
        }

        text.AppendLine();
        text.AppendLine("## Assumptions and limits");
        text.AppendLine(report.Assumptions);
        text.AppendLine("Spacecraft limits — Unsupported ship abilities include phasing and reveal-until effects. Searches cover the library only because the simulator has no graveyard.");
        text.AppendLine(FormattableString.Invariant($"Commander Spellbook combos excluded from these games — {skippedCombos.Count}."));
        foreach (GoldfishSkippedCombo combo in skippedCombos.Take(5))
        {
            string names = combo.CardNames.Count == 0 ? "(unnamed combo)" : string.Join(", ", combo.CardNames);
            text.AppendLine($"- {names} — {combo.Reason}.");
        }
        text.AppendLine();
        text.AppendLine("What changes to the deck or how I play it would most improve my chances at the bracket I want to play?");
        return text.ToString();
    }

    private static void AppendPodLine(StringBuilder text, GoldfishReport report)
    {
        if (report.Pod is { } pod)
        {
            text.AppendLine($"Named pod: {string.Join(", ", pod.Select(OpponentName))}.");
        }
        else
        {
            var odds = report.Pods.Select(result => FormatBracketOdds(result.Bracket!.Value));
            text.AppendLine($"Opponent seat odds: {string.Join("; ", odds)}.");
        }

        text.AppendLine();
    }

    private static string FormatBracketOdds(int bracket)
    {
        var odds = PodProfile.ArchetypesForBracket(bracket).Select(entry =>
            FormattableString.Invariant($"{OpponentName(entry.Profile.Archetype!.Value)} {entry.Odds:0%}"));
        return $"bracket {bracket} ({string.Join(", ", odds)})";
    }

    private static void AppendOpponentResults(StringBuilder text, GoldfishReport report)
    {
        text.AppendLine();
        text.AppendLine("## Results by opponent type");
        text.AppendLine();
        text.AppendLine("| Bracket | Opponent | Share of seats | Your win rate when present (95% interval) | Losses to win attempts | Losses to damage |");
        text.AppendLine("| --- | --- | ---: | ---: | ---: | ---: |");
        foreach (PodResult pod in report.Pods)
        {
            foreach (PodArchetypeResult result in pod.Archetypes)
            {
                var (lower, upper) = result.WinRateInterval;
                text.AppendLine(FormattableString.Invariant(
                    $"| {pod.Bracket} | {OpponentName(result.Archetype)} | {result.SeatShare:0.0%} | {result.WinRate:0.0%} ({lower:0.0%}–{upper:0.0%}) | {result.WinAttemptLosses} | {result.DamageLosses} |"));
            }
        }

        if (report.Pod is not null)
        {
            return;
        }

        text.AppendLine();
        text.AppendLine("## If the pod mix is different");
        text.AppendLine();
        text.AppendLine("These win rates are approximate. The seat odds are assumptions because no source gives them by bracket.");
        text.AppendLine();
        text.AppendLine("| Bracket | Opponent | Your win rate if twice as common | Your win rate if half as common |");
        text.AppendLine("| --- | --- | ---: | ---: |");
        foreach (PodResult pod in report.Pods)
        {
            foreach (PodArchetypeResult result in pod.Archetypes)
            {
                text.AppendLine(FormattableString.Invariant(
                    $"| {pod.Bracket} | {OpponentName(result.Archetype)} | {result.TwiceAsCommonWinRate:0.0%} | {result.HalfAsCommonWinRate:0.0%} |"));
            }
        }
    }

    private static string OpponentName(PodArchetype archetype) => archetype.ToString().ToLowerInvariant();

    private static string CardNames(IReadOnlyList<GoldfishCoverage.Card> cards) =>
        cards.Count == 0 ? "none" : string.Join(", ", cards.Select(card => card.Name));

    private static string WinTurns(PodResult result) => result.WinTurns is { } turns
        ? string.Create(CultureInfo.InvariantCulture, $"{turns.Median:0.#} ({turns.First:0.#}–{turns.Third:0.#})")
        : "No wins";
}
