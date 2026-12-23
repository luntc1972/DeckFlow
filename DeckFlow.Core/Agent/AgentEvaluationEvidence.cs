namespace DeckFlow.Core.Agent;

/// <summary>Checks the provenance and comparability of normalized evaluation observations.</summary>
public static class AgentEvaluationEvidence
{
    internal const int LegacySchemaVersion = 1;
    /// <summary>The schema version written for current agent observations.</summary>
    public const int ObservationSchemaVersion = 2;

    internal static string? Check<T>(
        AgentEvaluationRequest request,
        AgentDeckRevision revision,
        AgentEvidence<T>? evidence,
        bool allowPartial = false) => CheckProblems(request, revision, evidence, allowPartial).FirstOrDefault();

    internal static IEnumerable<string> CheckProblems<T>(
        AgentEvaluationRequest request, AgentDeckRevision revision, AgentEvidence<T>? evidence, bool allowPartial = false)
    {
        if (evidence is null)
        {
            yield return "Observation is missing.";
            yield break;
        }

        if (evidence.DeckRevisionId != revision.RevisionId || evidence.IntentRevisionId != revision.IntentRevisionId
            || (evidence.DeckHash is { } deckHash && deckHash != revision.DeckHash))
        {
            yield return "Observation belongs to a different deck or intent revision.";
        }

        if (evidence.Result is null
            || (!evidence.CanAssessRequiredGoal()
                && !(allowPartial && (evidence.Status is AgentEvidenceStatus.Available or AgentEvidenceStatus.Partial)
                    && (evidence.Completeness is AgentEvidenceCompleteness.Complete or AgentEvidenceCompleteness.Partial)
                    && evidence.Freshness == AgentEvidenceFreshness.Fresh)))
        {
            yield return "Observation is unavailable, stale or incomplete.";
        }

        if (evidence.SchemaVersion is not (LegacySchemaVersion or ObservationSchemaVersion)
            || evidence.EvidenceId == Guid.Empty || string.IsNullOrWhiteSpace(evidence.Tool)
            || evidence.Tool.Contains("goldfish", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(evidence.ParameterHash))
        {
            yield return "Observation has an unsupported tool, schema or parameter scope.";
        }

        if (!InWindow(request, evidence.ObservedAt))
        {
            yield return "Observation falls outside the common evidence window.";
        }

        var fingerprint = evidence.Fingerprint;
        if (string.IsNullOrWhiteSpace(fingerprint.Source)
            || (fingerprint.RemoteEndpoint is null
                ? string.IsNullOrWhiteSpace(fingerprint.LocalContentHash) && string.IsNullOrWhiteSpace(fingerprint.LocalVersion)
                : string.IsNullOrWhiteSpace(fingerprint.ResponseHash)
                    || fingerprint.ResponseObservedAt is not { } observedAt || !InWindow(request, observedAt)))
        {
            yield return "Observation has no source fingerprint within the common evidence window.";
        }

        var seal = request.Spec.ToolSettings;
        if (evidence.Settings.Seed != seal.Seed)
        {
            yield return "Observation seed differs from the sealed seed.";
        }

        if (evidence.Settings.Bracket != seal.Bracket
            || !ContainsSettings(evidence.Settings.FeatureFlags, seal.FeatureFlags)
            || !ContainsSettings(evidence.Settings.Parameters, seal.Parameters))
        {
            yield return "Observation settings differ from sealed settings.";
        }
    }

    internal static string? Compare<T>(AgentEvidence<T> before, AgentEvidence<T> after) =>
        CompareProblems(before, after).FirstOrDefault();

    internal static IEnumerable<string> CompareProblems<T>(AgentEvidence<T> before, AgentEvidence<T> after)
    {
        if (before.Tool != after.Tool || before.Provider != after.Provider
            || before.ParameterHash != after.ParameterHash || before.SolverVersion != after.SolverVersion
            || !SameSettings(before.Settings.FeatureFlags, after.Settings.FeatureFlags)
            || !SameSettings(before.Settings.Parameters, after.Settings.Parameters))
        {
            yield return "Baseline and candidate use different tools, providers, parameters, solver versions or settings.";
        }

        var baseline = before.Fingerprint;
        var candidate = after.Fingerprint;
        if (baseline.Source != candidate.Source || baseline.LocalContentHash != candidate.LocalContentHash
            || baseline.LocalVersion != candidate.LocalVersion || baseline.RemoteEndpoint != candidate.RemoteEndpoint
            || baseline.ResponseHash != candidate.ResponseHash)
        {
            yield return "Baseline and candidate have incompatible source fingerprints.";
        }
    }

    private static bool InWindow(AgentEvaluationRequest request, DateTimeOffset value) =>
        request.EvidenceWindowStart != default && request.EvidenceWindowEnd != default
        && value >= request.EvidenceWindowStart && value <= request.EvidenceWindowEnd;

    private static bool SameSettings<T>(IReadOnlyDictionary<string, T> left, IReadOnlyDictionary<string, T> right) =>
        left.Count == right.Count && ContainsSettings(left, right);

    private static bool ContainsSettings<T>(IReadOnlyDictionary<string, T> actual, IReadOnlyDictionary<string, T> required) =>
        required.All(setting => actual.TryGetValue(setting.Key, out var value)
            && EqualityComparer<T>.Default.Equals(value, setting.Value));
}
