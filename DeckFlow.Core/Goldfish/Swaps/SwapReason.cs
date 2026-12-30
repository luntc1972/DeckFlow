using DeckFlow.Core.CutLab;
using static DeckFlow.Core.Goldfish.Swaps.SwapVerdictRules;

namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Explains the evidence behind a proposed card swap.</summary>
internal static class SwapReason
{
    // A tenth of a card is a judgement about what is worth reporting.
    private const double MinimumCardsSeenChange = 0.1;

    /// <summary>Combines measured gains, losses and modeling limits into an explanation.</summary>
    internal static SwapAnswer Explain(SwapEvidence evidence, SwapMeasurement measured, SwapVerdict verdict,
        string reason, IReadOnlyList<InteractionCard> uncovered, SwapThemeFit themes,
        PairedWinInterval? adverseNormalPace = null) =>
        new(verdict, Reasons(evidence, measured, reason, adverseNormalPace).ToArray(),
            GivesUp(evidence, uncovered, themes.LostThemes).ToArray(), Notes(evidence, measured, verdict, adverseNormalPace).ToArray())
        {
            FitsYourPlan = themes.Descriptions
        };

    /// <summary>Summarizes the effect of removing or replacing a card.</summary>
    internal static string Contribution(IReadOnlyList<string> outgoing, IReadOnlyList<string> incoming,
        SwapContribution contribution) =>
        $"{DescribeContribution(outgoing, contribution.Outgoing, past: true)} " +
        DescribeContribution(incoming, contribution.Incoming, past: false);

    /// <summary>Describes how the card contributed to the measured result.</summary>
    private static string DescribeContribution(IReadOnlyList<string> names, SwapDifference difference, bool past)
    {
        bool plural = names.Count > 1;
        string subject = JoinDescriptions(names) + (plural ? " together" : "");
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

    /// <summary>Collects the observations that support the swap verdict.</summary>
    private static IEnumerable<string> Reasons(SwapEvidence evidence, SwapMeasurement measured, string reason,
        PairedWinInterval? adverseNormalPace)
    {
        yield return reason;

        var normalPace = NormalPaceBounds(measured);
        if (adverseNormalPace is { } adverse)
        {
            if (normalPace is { } primary)
                yield return $"The primary reading's normal-pace opponent win-rate interval was {FormatInterval(primary)}.";

            yield return $"The adverse reading's normal-pace opponent win-rate interval was {FormatInterval(adverse)}.";
        }
        else if (normalPace is { Upper: < -MinimumDifference } regression)
        {
            yield return $"The normal-pace opponent win-rate difference was estimated at {FormatInterval(regression)}.";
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

    /// <summary>Identifies capabilities lost when the outgoing cards leave.</summary>
    private static IEnumerable<string> GivesUp(SwapEvidence evidence, IReadOnlyList<InteractionCard> uncovered,
        IReadOnlyList<string> lostThemes)
    {
        foreach (var (role, minimum) in evidence.Before.Floors)
        {
            int afterCount = evidence.After.CountTowardFloor(role);
            if (evidence.Before.CountTowardFloor(role) >= minimum && afterCount < minimum)
            {
                string label = role switch
                {
                    CutLabRoleKeys.InteractionTargeted => "targeted interaction",
                    CutLabRoleKeys.InteractionMass => "board wipes",
                    CutLabRoleKeys.Protection => "protection",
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
            string description = InteractionLost(removed);
            yield return $"{char.ToUpperInvariant(description[0])}{description[1..]}.";
        }

        foreach (var card in evidence.Out.Where(card => card.UnreadLines.Count > 0))
            yield return Unread(card);

        foreach (string theme in lostThemes)
            yield return $"The swap leaves fewer {theme} cards for your commander.";
    }

    /// <summary>Collects qualifications relevant to interpreting the comparison.</summary>
    private static IEnumerable<string> Notes(SwapEvidence evidence, SwapMeasurement measured, SwapVerdict verdict,
        PairedWinInterval? adverseNormalPace)
    {
        if (measured.Opponents.Count == 0 && measured.PairedNormalPace is null && adverseNormalPace is null)
            yield return "Opponents: not measurable for this deck.";

        foreach (var (delay, winRate) in measured.Opponents)
        {
            if (delay > 0 && Bounds(null, winRate) is { } delayed && (delayed.Lower > 0 || delayed.Upper < 0))
            {
                string delayLabel = delay == 1 ? "1 turn" : $"{delay} turns";
                yield return $"With opponents delayed by {delayLabel} as a sensitivity scenario, the win-rate difference was estimated at {FormatInterval(delayed)}.";
            }
        }

        if (verdict == SwapVerdict.CannotTell && measured.PairedHeadline is { } headline
            && headline.Interval is not { Lower: >= -MinimumDifference, Upper: <= MinimumDifference }
            && headline.Interval is { Lower: <= MinimumDifference, Upper: >= -MinimumDifference })
        {
            yield return $"{headline.Counts.Discordant} of {headline.Counts.Games} matched games differed at the tested turn.";
        }

        if (verdict is SwapVerdict.CannotTell or SwapVerdict.FasterYourCall)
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

    /// <summary>Checks which modeled answers the swap removes.</summary>
    internal static string InteractionLost(InteractionCard removed)
    {
        var jobs = Targets.Where(target => removed.Hits.HasFlag(target.Target))
            .Select(target => target.Label).ToList();
        if (removed.Jobs.HasFlag(InteractionJob.ClearBoard))
            jobs.Add("board wipes");
        if (removed.Jobs.HasFlag(InteractionJob.ProtectOwn))
            jobs.Add("protection");
        string description = JoinDescriptions(jobs, "interaction");

        return $"{description} from {removed.Name}";
    }

    /// <summary>Combines the available descriptions into a readable list.</summary>
    internal static string JoinDescriptions(IReadOnlyList<string> descriptions, string empty = "") =>
        descriptions.Count == 0 ? empty : CutLabCardNames.JoinCardNames(descriptions);

    /// <summary>Describes abilities the simulator could not evaluate.</summary>
    private static string Unread(SwapCardFacts card) => $"Not read on {card.Name}: {string.Join(" / ", card.UnreadLines)}";

    /// <summary>Formats the uncertainty interval for the estimated change.</summary>
    private static string FormatInterval(PairedWinInterval interval) =>
        FormattableString.Invariant($"{interval.Lower * 100:+0.##;-0.##;0} to {interval.Upper * 100:+0.##;-0.##;0} percentage points");

    /// <summary>Checks whether a share changed enough to mention in the report.</summary>
    private static bool IsMeaningfulShareChange(double before, double after) =>
        Math.Abs(after - before) >= MinimumDifference - DifferenceTolerance;

    /// <summary>Describes the direction and size of a change in share.</summary>
    private static string ShareChange(string label, double before, double after) =>
        FormattableString.Invariant($"{label} went from {before:0.##%} to {after:0.##%}.");
}
