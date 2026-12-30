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
        if (report.Health is { } health)
        {
            AppendHealth(text, health, report.Coverage.Share);
        }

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
        if (report.Scenarios is { } scenarios)
        {
            text.AppendLine("## Approximate reading scenarios");
            for (int index = 0; index < scenarios.Count; index++)
            {
                text.AppendLine($"Bracket {report.Pods[index].Bracket} — {scenarios[index].Summary}");
            }
            text.AppendLine(GoldfishScenarios.Caveat);
            text.AppendLine();
        }

        text.AppendLine("## Cards the simulator could not read");
        text.AppendLine(report.UnmodelledCardNames.Count == 0
            ? "None flagged."
            : string.Join(", ", report.UnmodelledCardNames));
        text.AppendLine();
        text.AppendLine("## Oracle text coverage");
        text.AppendLine(FormattableString.Invariant(
            $"Fully read nonland copies — {coverage.FullCopies}/{coverage.NonlandCopies} ({coverage.Share:P1})."));
        if (coverage.Approximation is { } approximation)
        {
            foreach (string line in coverage.ApproximateLines())
            {
                text.AppendLine(line);
            }

            if (approximation.RespondsToOpponentCasts)
            {
                text.AppendLine("Approximate effects that respond to opponents casting spells do nothing in the solo run.");
            }
        }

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
        if (report.LearnedPlay is { Count: > 0 } learned)
        {
            AppendLearnedPlay(text, learned);
        }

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

    /// <summary>Adds the learned pilot’s decisions to the report.</summary>
    private static void AppendLearnedPlay(StringBuilder text, IReadOnlyList<GoldfishLearnReport> reports)
    {
        text.AppendLine("## Learned play");
        foreach (var report in reports)
        {
            text.AppendLine();
            text.AppendLine(FormattableString.Invariant($"### Bracket {report.Bracket}"));
            string samples = string.Join(", ", report.UsableSamples.Select(count => FormattableString.Invariant($"{count:N0}")));
            text.AppendLine(FormattableString.Invariant(
                $"Learned from {report.Score.ToLowerInvariant()}. Usable samples by round — {samples}. Rounds kept — {report.RoundsKept}."));
            text.AppendLine(report.Summary);
            AppendLearnComparison(text, report.Comparison);
            if (report.SoloComparison is { } solo)
            {
                text.AppendLine("Without rivals, using the bracket 3 choices");
                AppendLearnComparison(text, solo);
            }

            if (report.HelpfulCards is { } helpful)
            {
                text.AppendLine("Cards that helped when cast");
                foreach (var (threat, cards) in helpful)
                {
                    text.AppendLine($"- {threat} — {(cards.Length == 0 ? "None qualified." : string.Join(", ", cards))}");
                }
            }

            if (report.FrequentChanges is { } changes)
            {
                text.AppendLine("Most frequent changes in the bracket games");
                if (changes.Count == 0)
                {
                    text.AppendLine("- No choices changed.");
                }

                foreach (var change in changes)
                {
                    text.AppendLine(FormattableString.Invariant(
                        $"- {change.From} → {change.To}, {change.TurnBand}, {change.Threat} ({change.Count:N0})"));
                }
            }
        }

        text.AppendLine(reports[0].CardReadingNote);
        text.AppendLine();
    }

    /// <summary>Presents the comparison between the original and learned pilots.</summary>
    private static void AppendLearnComparison(StringBuilder text, GoldfishLearnComparison comparison)
    {
        var wins = comparison.WinRate;
        text.AppendLine(FormattableString.Invariant(
            $"- Win rate over {comparison.Games:N0} pairs — {wins.Today:P1} today, {wins.Learned:P1} learned. {LearnInterval(wins, 100, "points")}"));
        var turns = comparison.MeanWinTurn;
        text.AppendLine(turns.Difference is null ? "- No pairs in which both ways won."
            : FormattableString.Invariant(
                $"- Mean win turn over {comparison.BothWon:N0} pairs both ways won — {turns.Today:F2} today, {turns.Learned:F2} learned. {LearnInterval(turns, 1, "turns")}"));
    }

    /// <summary>Formats the uncertainty around the learned result.</summary>
    private static string LearnInterval(GoldfishLearnMetric metric, int scale, string unit)
    {
        string difference = FormattableString.Invariant($"Change {metric.Difference * scale:+0.00;-0.00;0.00} {unit}.");
        return metric.Low is null ? difference : FormattableString.Invariant(
            $"{difference} 95% interval {metric.Low * scale:+0.00;-0.00;0.00} to {metric.High * scale:+0.00;-0.00;0.00} {unit}.");
    }

    /// <summary>Writes one multiplayer result with its sample size.</summary>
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

    /// <summary>Formats the odds for the requested bracket.</summary>
    private static string FormatBracketOdds(int bracket)
    {
        var odds = PodProfile.ArchetypesForBracket(bracket).Select(entry =>
            FormattableString.Invariant($"{OpponentName(entry.Profile.Archetype!.Value)} {entry.Odds:0%}"));
        return $"bracket {bracket} ({string.Join(", ", odds)})";
    }

    /// <summary>Adds the results grouped by opposing deck or profile.</summary>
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

    /// <summary>Selects a readable opponent label for the report.</summary>
    private static string OpponentName(PodArchetype archetype) => archetype.ToString().ToLowerInvariant();

    /// <summary>Joins the relevant card names for display.</summary>
    private static string CardNames(IReadOnlyList<GoldfishCoverage.Card> cards) =>
        cards.Count == 0 ? "none" : string.Join(", ", cards.Select(card => card.Name));

    /// <summary>Summarizes model health and coverage in the report.</summary>
    private static void AppendHealth(StringBuilder text, GoldfishHealth health, double coverage)
    {
        text.AppendLine("## Deck health");
        text.AppendLine();
        text.AppendLine($"Measured against opponents who do nothing, counting turn {health.FirstCountedTurn} and later. Answers stay in hand, so real games may leave you with fewer cards. Cards the simulator has no use for, mostly unread noncreature cards, are cast last and do nothing.");
        if (coverage < GoldfishCoverage.ReliableShare)
        {
            text.AppendLine("Too few of this deck's cards are read, so flooding and topdecking probably look worse here than they are.");
        }

        text.AppendLine();
        text.AppendLine($"- **Low on mana:** {Percent(health.LowManaShare)} of games ({Percent(health.RepeatedLowManaShare)} on two or more turns). You had three mana or less and a spell you could not afford.");
        string colorCards = health.ColorStuckCards.Count > 0 ? $" Most often: {NamedShares(health.ColorStuckCards)}." : "";
        text.AppendLine($"- **Wrong colors:** {Percent(health.ColorStuckShare)} of games ({Percent(health.ColorStuckOnlyShare)} were never low on mana). You had enough mana for a spell but not its colors.{colorCards}");
        text.AppendLine($"- **Flooded:** {Percent(health.FloodedShare)} of games ({Percent(health.RepeatedFloodedShare)} on two or more turns). You ended a turn with three or more unused mana and no spells in hand, not counting rituals or spells with a land on the other side.");
        string topdeckTurns = health.MedianFirstTopdeckTurn is not null
            ? $", usually from turn {Number(health.MedianFirstTopdeckTurn)}, for {Number(health.MeanTopdeckTurns)} turns on average"
            : "";
        text.AppendLine($"- **Topdecking:** {Percent(health.TopdeckingShare)} of games{topdeckTurns}. You ended a turn with at most one card in hand.");
        if (health.HasSupportedCombo)
        {
            var turnTen = health.Turns.FirstOrDefault(row => row.Turn == 10);
            string missing = health.MissingComboPieces.Count > 0
                ? $" Most often missing on turn 10, when one card short: {NamedShares(health.MissingComboPieces)}."
                : "";
            text.AppendLine($"- **Combos:** Put together by turn 10 in {Percent(turnTen?.ComboAssembledShare)} of games as played (tutors and card draw), {Percent(turnTen?.ComboDrawsAloneShare)} from normal draws only.{missing}");
        }
        else
        {
            text.AppendLine("- **Combos:** This deck has no supported combo.");
        }

        text.AppendLine();
        string comboHeaders = health.HasSupportedCombo ? " Combo, as played | Combo, normal draws only |" : "";
        string comboSeparators = health.HasSupportedCombo ? " --- | --- |" : "";
        text.AppendLine($"| Turn | Games still going | Low on mana | Flooded | Topdecking | Unused mana | Cards seen |{comboHeaders}");
        text.AppendLine($"| --- | --- | --- | --- | --- | --- | --- |{comboSeparators}");
        foreach (var row in health.Turns.Where(row => row.Turn is 3 or 4 or 5 or 6 or 8 or 10))
        {
            string comboCells = health.HasSupportedCombo
                ? $" {Percent(row.ComboAssembledShare)} | {Percent(row.ComboDrawsAloneShare)} |"
                : "";
            text.AppendLine($"| {row.Turn} | {row.GamesStillGoing} | {Percent(row.LowManaShare)} | {Percent(row.FloodedShare)} | {Percent(row.TopdeckingShare)} | {Number(row.MeanUnspentMana)} | {Number(row.MeanCardsSeen)} |{comboCells}");
        }

        text.AppendLine();
        text.AppendLine("Cards seen means your opening hand plus cards drawn and playable cards exiled from the top. Cards searched up do not count.");
        if (health.HasSupportedCombo)
        {
            text.AppendLine("The combo columns count all games, including those already over. A combo counts as put together once every piece is in hand, in play or in the command zone, even if not cast yet.");
        }

        text.AppendLine();
        text.AppendLine("### After a board wipe");
        text.AppendLine();
        text.AppendLine("Games still going after your turn 5, 6 or 7 were replayed with a wipe that destroys all your creatures, unless you could stop it. Games that ended sooner are left out, so win rates here can differ from the main table.");
        text.AppendLine();
        text.AppendLine("| Opponents | Games | Win rate without the wipe | Win rate with it | Wipe stopped | Creatures lost | Cards left in hand | Got their power back | Turns to get it back |");
        text.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (var wipe in health.Wipes)
        {
            string label = wipe.Bracket is int bracket ? $"Bracket {bracket}" : "No opposition";
            string games = wipe.Games > 0 ? Number(wipe.Games) : "—";
            string stopped = Percent(wipe.Bracket is null ? null : wipe.StoppedShare);
            text.AppendLine($"| {label} | {games} | {Percent(wipe.WinRateWithoutWipe)} | {Percent(wipe.WinRateWithWipe)} | {stopped} | {Number(wipe.MeanCreaturesDestroyed)} | {Number(wipe.MeanCardsInHand)} | {Percent(wipe.RegainedPowerShare)} | {Number(wipe.MedianTurnsToRegainPower)} |");
        }

        text.AppendLine();
        text.AppendLine("Creatures lost is an average over all these games. Power back means your creatures' total power reached what it was before the wipe, counted among games that lost creatures. Turns to get it back is the median; a dash means fewer than half got there, or no game lost creatures. Wipe stopped is not shown without opposition. Cards the simulator has no use for are cast only in the no-opposition games, so do not compare cards left in hand between that row and the bracket rows.");
        text.AppendLine();
    }

    /// <summary>Formats shares alongside the corresponding outcome names.</summary>
    private static string NamedShares(IReadOnlyList<GoldfishNamedShare> cards) =>
        string.Join(", ", cards.Select(card => $"{card.Name} ({Percent(card.Share)})"));

    /// <summary>Formats a proportion as a percentage for display.</summary>
    private static string Percent(double? value) => value?.ToString("0.0%", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Formats a numeric result consistently across locales.</summary>
    private static string Number(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Describes the distribution of winning turns.</summary>
    private static string WinTurns(PodResult result) => result.WinTurns is { } turns
        ? string.Create(CultureInfo.InvariantCulture, $"{turns.Median:0.#} ({turns.First:0.#}–{turns.Third:0.#})")
        : "No wins";
}
