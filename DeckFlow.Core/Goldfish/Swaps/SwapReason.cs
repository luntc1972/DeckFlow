using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.Swaps.SwapVerdictRules;

namespace DeckFlow.Core.Goldfish.Swaps;

internal static class SwapReason
{
    // A tenth of a card is a judgement about what is worth reporting.
    private const double MinimumCardsSeenChange = 0.1;

    internal static SwapAnswer Explain(SwapEvidence evidence, SwapMeasurement measured, SwapVerdict verdict,
        string reason, IReadOnlyList<InteractionCard> uncovered) =>
        new(verdict, Reasons(evidence, measured, reason).ToArray(), GivesUp(evidence, uncovered).ToArray(),
            Notes(evidence, measured, verdict).ToArray());

    internal static string Contribution(IReadOnlyList<string> outgoing, IReadOnlyList<string> incoming,
        SwapContribution contribution) =>
        $"{DescribeContribution(outgoing, contribution.Outgoing, past: true)} " +
        DescribeContribution(incoming, contribution.Incoming, past: false);

    private static string DescribeContribution(IReadOnlyList<string> names, SwapDifference difference, bool past)
    {
        bool plural = names.Count > 1;
        string subject = plural ? $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]} together" : names[0];
        if (!difference.IsGain && !difference.IsLoss)
        {
            string adds = past ? "added" : plural ? "add" : "adds";
            return $"{subject} {adds} no measurable speed.";
        }

        string points = FormattableString.Invariant($"{Math.Abs(difference.Mean) * 100:0.#}");
        string unit = points == "1" ? "point" : "points";
        string verb = difference.IsLoss
            ? (past ? "slowed" : plural ? "slow" : "slows") + " the deck by"
            : past ? "added" : plural ? "add" : "adds";
        return $"{subject} {verb} about {points} {unit}.";
    }

    private static IEnumerable<string> Reasons(SwapEvidence evidence, SwapMeasurement measured, string reason)
    {
        yield return reason;

        if (evidence.Out.Concat(evidence.In).All(card => card.Interaction is null))
        {
            foreach (var (delay, winRate) in measured.Opponents.Where(test => test.WinRate.IsLoss))
                yield return OpponentLoss(delay, winRate);
        }

        if (measured.Before is { } before && measured.After is { } after)
        {
            int turn = evidence.HeadlineTurn;
            if (before.Turns.FirstOrDefault(entry => entry.Turn == turn)?.MeanCardsSeen is double oldSeen
                && after.Turns.FirstOrDefault(entry => entry.Turn == turn)?.MeanCardsSeen is double newSeen
                && Math.Abs(newSeen - oldSeen) >= MinimumCardsSeenChange - DifferenceTolerance)
            {
                var direction = newSeen > oldSeen ? "rose" : "fell";
                yield return FormattableString.Invariant(
                    $"Cards seen by turn {turn} {direction} from {oldSeen:0.##} to {newSeen:0.##}.");
            }

            if (before.LowManaShare is double oldLow && after.LowManaShare is double newLow && IsMeaningfulShareChange(oldLow, newLow))
                yield return ShareChange("Games with low mana", oldLow, newLow);

            if (before.ColorStuckShare is double oldColor && after.ColorStuckShare is double newColor && IsMeaningfulShareChange(oldColor, newColor))
                yield return ShareChange("Games stuck with the wrong colors", oldColor, newColor);
        }

        var soloBefore = measured.SoloBefore;
        var soloAfter = measured.SoloAfter;
        if (soloBefore.Games > 0 && soloAfter.Games > 0)
        {
            (string Label, int Before, int After)[] wins =
            [
                ("Combo wins", soloBefore.Wins.Combo, soloAfter.Wins.Combo),
                ("Combat wins", soloBefore.Wins.Combat, soloAfter.Wins.Combat),
                ("Commander damage wins", soloBefore.Wins.CommanderDamage, soloAfter.Wins.CommanderDamage),
                ("Drain wins", soloBefore.Wins.Drain, soloAfter.Wins.Drain)
            ];

            foreach (var (label, oldWins, newWins) in wins)
            {
                double oldShare = (double)oldWins / soloBefore.Games;
                double newShare = (double)newWins / soloAfter.Games;
                if (IsMeaningfulShareChange(oldShare, newShare))
                    yield return ShareChange(label, oldShare, newShare);
            }
        }

        var outgoingSpells = evidence.Out.Where(card => !card.IsLand).ToArray();
        var incomingSpells = evidence.In.Where(card => !card.IsLand).ToArray();
        if (outgoingSpells.Length > 0 && incomingSpells.Length > 0)
        {
            double oldMana = outgoingSpells.Average(card => card.ManaValue);
            double newMana = incomingSpells.Average(card => card.ManaValue);
            if (oldMana != newMana)
            {
                string effect = newMana < oldMana ? "easier" : "harder";
                yield return FormattableString.Invariant(
                    $"Likely {effect} to curve out. The spells swapped in average {newMana:0.##} mana value, versus {oldMana:0.##} for the spells swapped out.");
            }
        }
    }

    private static IEnumerable<string> GivesUp(SwapEvidence evidence, IReadOnlyList<InteractionCard> uncovered)
    {
        foreach (var (role, minimum) in evidence.Before.Floors)
        {
            int afterCount = evidence.After.CountTowardFloor(role);
            if (evidence.Before.CountTowardFloor(role) >= minimum && afterCount < minimum)
            {
                string label = role switch
                {
                    "interaction-targeted" => "targeted interaction",
                    "interaction-mass" => "board wipes",
                    "protection" => "protection",
                    _ => "interaction"
                };
                yield return $"The deck falls below its minimum for {label} ({afterCount} of {minimum}).";
            }
        }

        foreach (var (target, label) in Targets)
        {
            if (evidence.Before.Answers.GetValueOrDefault(target) > 0 && evidence.After.Answers.GetValueOrDefault(target) == 0)
            {
                yield return $"The deck loses its last source of {label}.";
            }
        }

        foreach (var removed in uncovered)
        {
            var jobs = Targets.Where(target => removed.Hits.HasFlag(target.Target))
                .Select(target => target.Label).ToList();
            if (removed.Jobs.HasFlag(InteractionJob.ClearBoard))
                jobs.Add("board wipes");
            if (removed.Jobs.HasFlag(InteractionJob.ProtectOwn))
                jobs.Add("protection");
            var description = jobs.Count switch
            {
                0 => "interaction",
                1 => jobs[0],
                _ => $"{string.Join(", ", jobs.Take(jobs.Count - 1))} and {jobs[^1]}",
            };
            yield return $"{char.ToUpperInvariant(description[0])}{description[1..]} from {removed.Name}.";
        }

        foreach (var card in evidence.Out.Where(card => card.UnreadLines.Count > 0))
            yield return Unread(card);

        foreach (string status in new[] { "historic", "legendary" })
        {
            if (evidence.CommanderTexts.Any(text => HasWord(text, status)) &&
                evidence.Out.Count(card => HasStatus(card, status)) > evidence.In.Count(card => HasStatus(card, status)))
            {
                yield return $"The swap leaves fewer {status} cards for your commander.";
            }
        }
    }

    private static IEnumerable<string> Notes(SwapEvidence evidence, SwapMeasurement measured, SwapVerdict verdict)
    {
        if (measured.Opponents.Count == 0)
            yield return "Opponents: not measurable for this deck.";

        var interaction = evidence.Out.Concat(evidence.In).Where(card => card.Interaction is not null).ToArray();
        if (interaction.Length > 0 && interaction.All(card => card.Reading == GoldfishCardStatus.Full && card.UnreadLines.Count == 0))
        {
            foreach (var (delay, winRate) in measured.Opponents.Where(test => test.WinRate.IsLoss))
                yield return OpponentLoss(delay, winRate);
        }

        if (verdict is SwapVerdict.Change or SwapVerdict.FasterYourCall)
        {
            foreach (var card in evidence.In.Where(card => card.UnreadLines.Count > 0))
                yield return Unread(card);
        }

        foreach (string estimate in evidence.Out.Concat(evidence.In).SelectMany(card => card.Estimates).Distinct(StringComparer.Ordinal))
            yield return estimate;
    }

    private static readonly (InteractionTarget Target, string Label)[] Targets =
    [
        (InteractionTarget.Creature, "creature removal"),
        (InteractionTarget.Artifact, "artifact removal"),
        (InteractionTarget.Enchantment, "enchantment removal"),
        (InteractionTarget.Planeswalker, "planeswalker removal"),
        (InteractionTarget.Land, "land removal"),
        (InteractionTarget.Spell, "counterspells")
    ];

    private static bool HasStatus(SwapCardFacts card, string status) => HasWord(card.TypeLine, "legendary")
        || (status == "historic" && (HasWord(card.TypeLine, "artifact") || HasWord(card.TypeLine, "saga")));

    private static bool HasWord(string text, string word) =>
        Regex.IsMatch(text, $@"\b{word}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Unread(SwapCardFacts card) => $"Not read on {card.Name}: {string.Join(" / ", card.UnreadLines)}";

    private static string OpponentLoss(int delay, SwapDifference winRate)
    {
        string pace = delay switch
        {
            0 => "at full speed",
            1 => "slowed by 1 turn",
            _ => $"slowed by {delay} turns"
        };
        return $"Against opponents {pace}, the win rate changed by {Difference(winRate)}.";
    }

    private static string Difference(SwapDifference difference) =>
        FormattableString.Invariant($"{difference.Mean * 100:+0.##;-0.##;0} points (margin {difference.Margin * 100:0.##})");

    private static bool IsMeaningfulShareChange(double before, double after) =>
        Math.Abs(after - before) >= MinimumDifference - DifferenceTolerance;

    private static string ShareChange(string label, double before, double after) =>
        FormattableString.Invariant($"{label} went from {before:0.##%} to {after:0.##%}.");
}
