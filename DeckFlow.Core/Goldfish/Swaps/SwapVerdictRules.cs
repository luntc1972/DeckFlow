namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Applies the swap decision rules in priority order.</summary>
public static class SwapVerdictRules
{
    /// <summary>The minimum win-rate difference, expressed as a fraction (0.01 is one percentage point).</summary>
    public const double MinimumDifference = 0.01;

    internal const double DifferenceTolerance = 1e-9;

    private static bool HasGain(SwapMeasurement measurement) =>
        measurement.Headline.IsGain && measurement.Headline.Mean >= MinimumDifference - DifferenceTolerance;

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

        SwapAnswer Explain(SwapVerdict verdict, string reason) =>
            SwapReason.Explain(evidence, measured, verdict, reason, uncovered, themes);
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

        var result = Evaluate(measured);
        if (evidence.Unfavourable is { } unfavourable && Evaluate(unfavourable).Verdict != result.Verdict)
        {
            return Explain(SwapVerdict.CannotTell,
                "The recommendation changes when the approximate card readings are less favourable to the swap.");
        }

        if (result.Verdict == SwapVerdict.Change && themes.LostThemes.Count > 0)
        {
            return HasGain(measured)
                ? Explain(SwapVerdict.FasterYourCall, "The swap wins sooner more often, with a tradeoff.")
                : Explain(SwapVerdict.YourCall,
                    "The incoming cards cover the interaction traded away, but the swap leaves fewer cards for your commander's plan.");
        }

        return Explain(result.Verdict, result.Reason);

        (SwapVerdict Verdict, string Reason) Evaluate(SwapMeasurement measurement)
        {
            var headline = measurement.Headline;
            bool gain = HasGain(measurement);
            bool loss = headline.IsLoss && headline.Mean <= -MinimumDifference + DifferenceTolerance;
            bool opponentLoss = outgoing.Length == 0 && incoming.Length == 0
                && measurement.Opponents.Any(test => test.WinRate.IsLoss);

            if (loss || opponentLoss)
            {
                string reason = loss
                    ? "The swap won less often in solo games."
                    : "The swap won less often against opponents.";
                if (evidence.In.Any(HasUnreadNonInteraction))
                    return (SwapVerdict.CannotTell, reason + " An incoming card has unread text.");
                if (incoming.Length > 0)
                    return (SwapVerdict.YourCall, reason + " It adds interaction in return.");
                return (SwapVerdict.Worse, reason);
            }

            if (replacesInteraction)
                return coversInteraction
                    ? (SwapVerdict.Change, "The incoming cards cover the interaction traded away.")
                    : (SwapVerdict.YourCall, "The swap changes which interaction you can count on.");

            if (incoming.Length > 0 && !gain)
                return (SwapVerdict.YourCall, "The swap adds interaction without a clear speed gain.");

            if (gain)
                return outgoing.Length > 0 || evidence.Out.Any(card => card.UnreadLines.Count > 0)
                    ? (SwapVerdict.FasterYourCall, "The swap wins sooner more often, with a tradeoff.")
                    : (SwapVerdict.Change, "The swap wins sooner more often.");

            if (cards.Any(HasUnreadNonInteraction))
                return (SwapVerdict.CannotTell, "Unread text could change the result.");

            if (outgoing.Length > 0)
            {
                string lost = SwapReason.JoinDescriptions(uncovered.Select(SwapReason.InteractionLost).ToArray());
                return (SwapVerdict.YourCall, $"The deck loses {lost}, with no clear speed gain.");
            }

            return (SwapVerdict.NoRealDifference, "The tests found no clear difference in win speed.");
        }
    }

    internal static bool InvolvesUnsupportedCombo(SwapEvidence evidence)
    {
        var cards = evidence.Out.Concat(evidence.In);
        return cards.Any(card => card.IsUnsupportedComboPiece)
            || ((evidence.UnsupportedComboBefore || evidence.UnsupportedComboAfter) && cards.Any(card => card.IsTutor));
    }

    private static bool HasUnreadNonInteraction(SwapCardFacts card) =>
        card.Interaction is null && card.UnreadLines.Count > 0;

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
