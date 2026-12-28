using System.Text;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class SwapTestText
{
    private static readonly (InteractionJob Job, string Label, string Floor)[] Jobs =
    [
        (InteractionJob.StopSpell, "stop a spell", CutLabRoleKeys.InteractionTargeted),
        (InteractionJob.RemoveOne, "remove one thing", CutLabRoleKeys.InteractionTargeted),
        (InteractionJob.ClearBoard, "clear the board", CutLabRoleKeys.InteractionMass),
        (InteractionJob.ProtectOwn, "protect your cards", CutLabRoleKeys.Protection),
    ];

    public static string Format(SwapTestData data)
    {
        var text = new StringBuilder();
        foreach (var variant in data.Variants)
        {
            text.AppendLine($"{variant.VerdictLabel}: {string.Join("; ", variant.Swaps.Select(swap => $"{swap.Out} > {swap.In}"))}");
            if (variant.Measurement is { } measured)
            {
                string headlineUncertainty = measured.PairedHeadline is { } headline
                    ? PairedInterval(headline)
                    : FormattableString.Invariant($"margin {measured.MarginPercentagePoints:F1}");
                text.AppendLine(FormattableString.Invariant(
                    $"Solo wins by turn {data.HeadlineTurn}: {measured.CurrentWinPercent:F1}% -> {measured.VariantWinPercent:F1}% ({measured.DifferencePercentagePoints:+0.0;-0.0;0.0} points, {headlineUncertainty})"));
                if (measured.PairedHeadline?.AccessedEither is int accessed)
                {
                    text.AppendLine(FormattableString.Invariant(
                        $"A swapped card was accessed by turn {data.HeadlineTurn} in {accessed:N0} of {measured.PairedHeadline.Games:N0} matched game pairs."));
                }

                foreach (var (delay, winRate) in measured.Opponents)
                {
                    string pace = delay == 0 ? "at normal pace" : $"at a {delay}-turn delay (sensitivity)";
                    string uncertainty = delay == 0 && measured.PairedNormalPace is { } normal
                        ? PairedInterval(normal)
                        : FormattableString.Invariant($"margin {winRate.Margin * 100:F1}");
                    text.AppendLine(FormattableString.Invariant(
                        $"Opponent win rate {pace}: {winRate.Mean * 100:+0.0;-0.0;0.0} points ({uncertainty})"));
                }
                AppendDetails(text, "Why", variant.Reasons);
            }
            else
            {
                text.AppendLine("Only screened. This swap needs a closer look before reporting win rates.");
            }

            AppendDetails(text, "Fits your plan", variant.FitsYourPlan);
            AppendDetails(text, "You give up", variant.GivesUp);
            AppendDetails(text, "Notes", variant.Notes);
            var changes = Jobs.Where(job => data.Interaction.Counts[job.Job] != variant.InteractionAfter.Counts[job.Job])
                .Select(job => DescribeChange(data.Interaction, variant.InteractionAfter, job)).ToArray();
            text.AppendLine(changes.Length == 0 ? "Interaction: no change" : $"Interaction: {string.Join("; ", changes)}");
            if (variant.ComboOdds is { } odds)
            {
                AppendComboOdds(text, odds);
            }
            text.AppendLine();
        }

        if (data.OpponentDelay is null && data.Variants.Any(variant => variant.Measurement is { Opponents.Count: > 0 }))
        {
            text.AppendLine("No tested opponent delay reached a 10% baseline win rate during screening.");
            text.AppendLine();
        }

        AppendTrustCheck(text, data.TrustCheck);
        text.AppendLine();
        text.AppendLine("Cards counted as interaction in your current deck");
        foreach (var (job, label, _) in Jobs)
        {
            var cards = data.Interaction.Cards.Where(card => card.Jobs.Contains(job)).Select(card =>
                card.Name + (card.Copies == 1 ? "" : $" ×{card.Copies}") + (card.FromOwner ? " (your correction)" : "")).ToArray();
            text.AppendLine($"  {label}: {(cards.Length == 0 ? "none" : string.Join("; ", cards))}");
        }

        text.AppendLine($"Unclear cards: {(data.Interaction.UnclearCards.Count == 0 ? "none" : string.Join("; ", data.Interaction.UnclearCards))}");
        text.AppendLine("To correct a card, list its jobs and what it hits under interaction in your swaps file.");
        return text.ToString();
    }

    private static string PairedInterval(SwapTestMeasurementData.PairedEvidenceData paired) =>
        FormattableString.Invariant(
            $"95% paired interval {paired.LowerPercentagePoints:+0.##;-0.##;0} to {paired.UpperPercentagePoints:+0.##;-0.##;0} points over {paired.Games:N0} games");

    private static void AppendComboOdds(StringBuilder text, SwapTestComboOddsData odds)
    {
        text.AppendLine("Combo odds");
        foreach (var row in odds.Rows)
        {
            text.AppendLine(FormattableString.Invariant(
                $"  By {row.CardsSeen} cards seen: {row.CurrentPercent:F1}% -> {row.VariantPercent:F1}%, counting tutors {row.CurrentPercentWithTutors:F1}% -> {row.VariantPercentWithTutors:F1}%"));
        }

        AppendCombos("Combos gained", odds.CombosAdded);
        AppendCombos("Combos lost", odds.CombosRemoved);
        text.AppendLine($"  Tutors counted: {(odds.TutorsCounted.Count == 0 ? "none" : string.Join("; ", odds.TutorsCounted))}");
        if (odds.TutorsNotCounted.Count > 0)
        {
            text.AppendLine($"  Tutors not counted: {string.Join("; ", odds.TutorsNotCounted)}. List what they find under tutors in your swaps file to count them.");
        }

        text.AppendLine($"  {odds.Meaning}");

        void AppendCombos(string label, IReadOnlyList<IReadOnlyList<string>> combos)
        {
            if (combos.Count > 0)
            {
                text.AppendLine($"  {label}: {string.Join("; ", combos.Select(combo => string.Join(" + ", combo)))}");
            }
        }
    }

    private static string DescribeChange(SwapTestInteractionData before, SwapTestInteractionData after,
        (InteractionJob Job, string Label, string Floor) job)
    {
        int previous = before.Counts[job.Job];
        int current = after.Counts[job.Job];
        string change = $"{job.Label} {previous} -> {current}";
        if (after.Floor(job.Floor) is not int floor)
        {
            return change;
        }

        int previousTotal = before.CountTowardFloor(job.Floor);
        int currentTotal = after.CountTowardFloor(job.Floor);
        return previousTotal == previous && currentTotal == current
            ? $"{change} (aim for {floor})"
            : $"{change} (combined total {previousTotal} -> {currentTotal}, aim for {floor})";
    }

    private static void AppendTrustCheck(StringBuilder text, SwapTestTrustData trust)
    {
        text.AppendLine("Trust check");
        var approximate = (trust.Coverage.ApproximateUnreadLines ?? [])
            .Concat((trust.Coverage.Approximation?.Cards ?? [])
                .Select(card => new GoldfishCoverage.ApproximateUnreadCard(card.Name, [])))
            .Concat(trust.SwappedCards.Where(card => card.Approximate)
                .Select(card => new GoldfishCoverage.ApproximateUnreadCard(card.Name, card.UnreadLines)))
            .DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var incomplete = trust.Coverage.NoneCards.Concat(trust.Coverage.PartialCards)
            .Concat(trust.SwappedCards.Where(card => card.ReadingStatus != GoldfishCardStatus.Full)
                .Select(card => new GoldfishCoverage.Card(card.Name, card.ReadingStatus, card.UnreadLines)))
            .DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
            .Where(card => !approximate.Any(other => string.Equals(card.Name, other.Name, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        text.AppendLine($"Cards with unread text ({incomplete.Length}): {(incomplete.Length == 0 ? "none" : string.Join("; ", incomplete.Select(card => card.Name)))}");
        var fullyRead = approximate.Where(card => card.Lines.Count == 0).Select(card => card.Name).ToArray();
        text.AppendLine($"Cards with approximate readings ({approximate.Length}): {(approximate.Length == 0 ? "none" : "")}".TrimEnd());
        if (fullyRead.Length > 0)
        {
            text.AppendLine($"  {string.Join("; ", fullyRead)}");
        }

        foreach (var card in approximate.Where(card => card.Lines.Count > 0))
        {
            text.AppendLine($"  {card.Name}. Still unread: {string.Join(" / ", card.Lines.Select(line => line.Text))}");
        }

        text.AppendLine($"Combos the simulator can't win with ({trust.SkippedCombos.Count}): {(trust.SkippedCombos.Count == 0 ? "none" : "")}".TrimEnd());
        foreach (var combo in trust.SkippedCombos)
        {
            text.AppendLine($"  {string.Join(" + ", combo.CardNames)}: {combo.Reason}");
        }

        foreach (var combo in trust.AddedSkippedCombos)
        {
            text.AppendLine($"  Added in {combo.Variant}: {string.Join(" + ", combo.CardNames)}: {combo.Reason}");
        }
    }

    private static void AppendDetails(StringBuilder text, string label, IReadOnlyList<string> details)
    {
        if (details.Count > 0)
        {
            text.AppendLine($"{label}: {string.Join(" ", details)}");
        }
    }
}
