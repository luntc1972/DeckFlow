using System.Security.Cryptography;
using System.Text.Json;

namespace DeckFlow.Core.Agent;

/// <summary>Builds evidence envelopes for complete goal observations.</summary>
public static class AgentGoalEvidenceEnvelope
{
    /// <summary>Wraps a complete observation using the sealed settings and producer provenance.</summary>
    public static AgentEvidence<AgentGoalObservation> Create(
        AgentRunSpec spec, AgentDeckRevision revision, AgentGoalKind kind, AgentGoalObservation observation,
        string producerVersion, DateTimeOffset observedAt,
        IReadOnlyDictionary<string, string>? fixedOptions = null, string? localContentHash = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(producerVersion);
        var tool = kind switch
        {
            AgentGoalKind.RoleCount => "goal-role-count",
            AgentGoalKind.Castability => "goal-castability",
            AgentGoalKind.StrategicAssessment => "goal-strategic",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        // Why: Comparable envelopes hash only producer configuration, never revision-specific inputs.
        var parameters = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Tool = tool,
            Version = producerVersion,
            Options = fixedOptions?.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray() ?? []
        });
        return new AgentEvidence<AgentGoalObservation>
        {
            EvidenceId = Guid.NewGuid(),
            Tool = tool,
            Provider = AgentProvider.Local,
            DeckRevisionId = revision.RevisionId,
            DeckHash = revision.DeckHash,
            IntentRevisionId = revision.IntentRevisionId,
            ParameterHash = Convert.ToHexString(SHA256.HashData(parameters)).ToLowerInvariant(),
            Settings = spec.ToolSettings,
            ObservedAt = observedAt,
            Fingerprint = new AgentSourceFingerprint
            {
                Source = SourceLabel(spec),
                LocalVersion = producerVersion,
                LocalContentHash = localContentHash,
                RemoteEndpoint = null
            },
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete,
            Truncated = false,
            Result = observation
        };
    }

    internal static string SourceLabel(AgentRunSpec spec) =>
        spec.Authorization.KnowledgeSource == AgentProvider.Local ? "local" : "prod";
}
