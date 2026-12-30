using System.Runtime.InteropServices;

namespace DeckFlow.Core.Goldfish;

/// <summary>Collects evidence about pilot choices across simulated games.</summary>
internal sealed class GoldfishLearnObservations(GoldfishLearnFeatures features)
{
    private readonly Dictionary<(string Card, GoldfishThreat Threat, GoldfishLearnTerms Cast, GoldfishLearnTerms Hold), int>
        _opportunities = [];

    /// <summary>Adds the result of a pilot comparison to the observations.</summary>
    internal void Observe(GoldfishDecision decision, CancellationToken token)
    {
        if (decision.Kind != GoldfishDecisionKind.Cast)
        {
            return;
        }

        var hold = features.Terms(decision, decision.Options.First(option => option.Id == GoldfishOption.HoldId));
        foreach (var option in decision.Options)
        {
            token.ThrowIfCancellationRequested();
            if (option.Id != GoldfishOption.HoldId)
            {
                var key = (option.Name, decision.Threat, features.Terms(decision, option), hold);
                CollectionsMarshal.GetValueRefOrAddDefault(_opportunities, key, out _)++;
            }
        }
    }

    /// <summary>Combines observations gathered in separate batches.</summary>
    internal void Merge(GoldfishLearnObservations other, CancellationToken token)
    {
        foreach (var (key, count) in other._opportunities)
        {
            token.ThrowIfCancellationRequested();
            CollectionsMarshal.GetValueRefOrAddDefault(_opportunities, key, out _) += count;
        }
    }

    /// <summary>Identifies outcomes that favor the alternative choice.</summary>
    internal IReadOnlyDictionary<string, string[]> Helpful(GoldfishLearnFit fit,
        Func<string, string> label, CancellationToken token)
    {
        var helpful = new List<(string Card, GoldfishThreat Threat, double Gain)>();
        foreach (var group in _opportunities.GroupBy(entry => (entry.Key.Card, entry.Key.Threat)))
        {
            token.ThrowIfCancellationRequested();
            var supported = group.Where(entry =>
                fit.IsSupported(entry.Key.Cast) && fit.IsSupported(entry.Key.Hold)).ToArray();
            if (supported.Length == 0)
            {
                continue;
            }

            int count = supported.Sum(entry => entry.Value);
            var contrast = new Dictionary<int, double>();
            foreach (var (key, occurrences) in supported)
            {
                double share = (double)occurrences / count;
                for (int i = 0; i < 3; i++)
                {
                    contrast[key.Cast[i]] = contrast.GetValueOrDefault(key.Cast[i]) + share;
                    contrast[key.Hold[i]] = contrast.GetValueOrDefault(key.Hold[i]) - share;
                }
            }

            contrast.Remove(0);
            double gain = 0;
            double variance = 0;
            foreach (var (row, weight) in contrast)
            {
                gain += weight * fit.Values[row];
                foreach (var (col, otherWeight) in contrast)
                {
                    variance += weight * otherWeight * fit.Covariance[row, col];
                }
            }

            if (gain > 3 * Math.Sqrt(Math.Max(0, variance)))
            {
                helpful.Add((group.Key.Card, group.Key.Threat, gain));
            }
        }

        return Enum.GetValues<GoldfishThreat>().ToDictionary(ThreatName, threat => helpful
            .Where(entry => entry.Threat == threat).OrderByDescending(entry => entry.Gain)
            .ThenBy(entry => entry.Card, StringComparer.Ordinal).Take(5).Select(entry => label(entry.Card)).ToArray());
    }

    /// <summary>Names the threat associated with the observed decision.</summary>
    internal static string ThreatName(GoldfishThreat threat) => threat switch
    {
        GoldfishThreat.AfterWipe => "After a wipe",
        GoldfishThreat.AfterRemoval => "After removal",
        GoldfishThreat.AfterCounterspell => "After a counterspell",
        GoldfishThreat.RivalAboutToWin => "Rival about to win",
        _ => "Normal",
    };
}
