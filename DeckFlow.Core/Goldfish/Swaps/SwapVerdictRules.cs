namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Applies the swap decision rules in priority order.</summary>
public static class SwapVerdictRules
{
    /// <summary>The minimum win-rate difference, expressed as a fraction (0.01 is one percentage point).</summary>
    public const double MinimumDifference = 0.01;

    internal const double DifferenceTolerance = 1e-9;

    /// <summary>Stores the range of measured outcomes used by the verdict.</summary>
    internal static PairedWinInterval? Bounds(PairedWinEvidence? paired, SwapDifference? legacy) =>
        paired?.Interval ?? (legacy is { Margin: > 0 } estimate
            ? new PairedWinInterval(estimate.Mean - estimate.Margin, estimate.Mean + estimate.Margin)
            : null);

    /// <summary>Selects the uncertainty bounds for the normal opponent pace.</summary>
    internal static PairedWinInterval? NormalPaceBounds(SwapMeasurement measurement) =>
        Bounds(measurement.PairedNormalPace, measurement.Opponents.FirstOrDefault(test => test.Delay == 0).WinRate);

    /// <summary>Decides a swap from the supplied evidence.</summary>
    public static SwapAnswer Decide(SwapEvidence evidence)
    {
        if (evidence.Out.Select(card => card.Name)
            .SequenceEqual(evidence.In.Select(card => card.Name), StringComparer.OrdinalIgnoreCase))
        {
            return new(SwapVerdict.NoRealDifference, ["All differences are zero."], [], []);
        }

        if (evidence.Measured is not { } measured)
        {
            return new(SwapVerdict.NotConfirmed, ["This swap did not reach the confirmation runs."], [], []);
        }

        var cards = evidence.Out.Concat(evidence.In).ToArray();
        var outgoing = evidence.Out.Select(card => card.Interaction).OfType<InteractionCard>().ToArray();
        var incoming = evidence.In.Select(card => card.Interaction).OfType<InteractionCard>().ToArray();
        var uncovered = UncoveredInteraction(outgoing, incoming);

        var themes = new SwapThemeFit(evidence);

        var adverseNormalPace = evidence.Unfavourable is { } scenario ? NormalPaceBounds(scenario) : null;
        // Explains why the comparison received this verdict.
        SwapAnswer Explain(SwapVerdict verdict, string reason) =>
            SwapReason.Explain(evidence, measured, verdict, reason, uncovered, themes,
                adverseNormalPace is { Upper: < -MinimumDifference } ? adverseNormalPace : null);
        if (InvolvesUnsupportedCombo(evidence))
        {
            return Explain(SwapVerdict.CannotTell,
                "The swap involves a combo the test cannot win with, or a tutor that could find a piece of one.");
        }

        var unread = cards.FirstOrDefault(card => card.Interaction is null && !card.IsLand
            && card.Reading == GoldfishCardStatus.None);
        if (unread is not null)
        {
            return Explain(SwapVerdict.CannotTell,
                $"None of {unread.Name}'s gameplay text could be read.");
        }

        bool replacesInteraction = outgoing.Length > 0 && incoming.Length > 0;
        bool coversInteraction = replacesInteraction
            && !evidence.Out.Any(HasUnreadNonInteraction)
            && uncovered.Count == 0;
        bool addsInteraction = UncoveredInteraction(incoming, outgoing).Count > 0;

        var result = Evaluate(measured);
        if (evidence.Unfavourable is { } unfavourable && Evaluate(unfavourable).Verdict != result.Verdict)
        {
            return Explain(SwapVerdict.CannotTell,
                "The recommendation changes when the approximate card readings are less favourable to the swap.");
        }

        if (result.Verdict == SwapVerdict.Change)
        {
            if (themes.LostThemes.Count > 0)
                return Explain(SwapVerdict.FasterYourCall, "The swap wins sooner more often, with a tradeoff.");

            var unreadIncoming = evidence.In.FirstOrDefault(card => card.UnreadLines.Count > 0);
            if (unreadIncoming is not null)
                return Explain(SwapVerdict.CannotTell, $"Unread gameplay text on {unreadIncoming.Name} could change the measured gain.");
        }

        return Explain(result.Verdict, result.Reason);

        // Applies evidence and coverage requirements to the proposed change.
        (SwapVerdict Verdict, string Reason) Evaluate(SwapMeasurement measurement)
        {
            var headline = Bounds(measurement.PairedHeadline, measurement.Headline);
            bool gain = headline is { Lower: > MinimumDifference };
            bool loss = headline is { Upper: < -MinimumDifference };
            bool opponentLoss = NormalPaceBounds(measurement) is { Upper: < -MinimumDifference };

            if (loss || opponentLoss)
            {
                string reason = loss
                    ? "The swap won less often in solo games."
                    : "The swap won less often against opponents at normal pace.";
                if (evidence.In.Any(HasUnreadNonInteraction))
                    return (SwapVerdict.CannotTell, reason + " An incoming card has unread text.");
                if (gain)
                    return (SwapVerdict.YourCall, reason + " The solo result improved.");
                if (addsInteraction)
                    return (SwapVerdict.YourCall, reason + " The incoming cards add interaction in return.");
                return (SwapVerdict.Worse, reason);
            }

            if (replacesInteraction && !coversInteraction)
                return (SwapVerdict.YourCall, "The swap changes which interaction you can count on.");

            if (gain)
                return (uncovered.Count > 0 || evidence.Out.Any(card => card.UnreadLines.Count > 0))
                    ? (SwapVerdict.FasterYourCall, "The swap wins sooner more often, with a tradeoff.")
                    : (SwapVerdict.Change, "The swap wins sooner more often.");

            if (cards.Any(HasUnreadNonInteraction))
                return (SwapVerdict.CannotTell, "Unread text could change the result.");

            if (coversInteraction && themes.LostThemes.Count > 0)
                return (SwapVerdict.YourCall,
                    "The incoming cards cover the interaction traded away, but the swap leaves fewer cards for your commander's plan.");

            if (addsInteraction)
                return (SwapVerdict.YourCall, "The swap adds interaction while the speed result remains uncertain or equivalent.");

            if (uncovered.Count > 0)
            {
                string lost = SwapReason.JoinDescriptions(uncovered.Select(SwapReason.InteractionLost).ToArray());
                return (SwapVerdict.YourCall, $"The deck loses {lost}, with no clear speed gain.");
            }

            if (headline is { Lower: >= -MinimumDifference, Upper: <= MinimumDifference })
                return (SwapVerdict.NoRealDifference, "The solo win-rate interval is within one percentage point either way.");

            return (SwapVerdict.CannotTell, headline is null
                ? "Confirmation needs a usable win-rate interval for this comparison."
                : "The solo win-rate interval is too wide for a clear recommendation.");
        }
    }

    /// <summary>Identifies comparisons involving a combo the engine cannot play.</summary>
    internal static bool InvolvesUnsupportedCombo(SwapEvidence evidence)
    {
        var cards = evidence.Out.Concat(evidence.In);
        return cards.Any(card => card.IsUnsupportedComboPiece)
            || (evidence.HasUnsupportedCombo && cards.Any(card => card.IsTutor));
    }

    /// <summary>Detects unread abilities outside the interaction model.</summary>
    private static bool HasUnreadNonInteraction(SwapCardFacts card) =>
        card.Interaction is null && card.UnreadLines.Count > 0;

    /// <summary>Identifies interaction that the simulation does not cover.</summary>
    internal static List<InteractionCard> UncoveredInteraction(InteractionCard[] outgoing, InteractionCard[] incoming)
    {
        var matched = new int[incoming.Length];
        Array.Fill(matched, -1);
        var uncovered = new List<InteractionCard>();
        for (int original = 0; original < outgoing.Length; original++)
        {
            if (!Match(original, new bool[incoming.Length]))
                uncovered.Add(outgoing[original]);
        }

        return uncovered;

        // Move a prior match if its original has another available replacement.
        // Matches a candidate against the relevant comparison rule.
        bool Match(int original, bool[] visited)
        {
            for (int replacement = 0; replacement < incoming.Length; replacement++)
            {
                if (visited[replacement] || !InteractionReader.Covers(incoming[replacement], outgoing[original]))
                    continue;

                visited[replacement] = true;
                if (matched[replacement] < 0 || Match(matched[replacement], visited))
                {
                    matched[replacement] = original;
                    return true;
                }
            }

            return false;
        }
    }
}
