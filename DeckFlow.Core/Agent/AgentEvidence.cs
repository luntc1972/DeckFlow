using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>
/// Typed normalized evidence bound to exact input revisions, settings and source.
/// </summary>
public sealed record AgentEvidence<T>
{
    /// <summary>Evidence schema version.</summary>
    public int SchemaVersion { get; init; } = AgentEvaluationEvidence.LegacySchemaVersion;

    /// <summary>Unique evidence identifier.</summary>
    public Guid EvidenceId { get; init; }

    /// <summary>Original evidence identifier on a cache hit; not independent evidence.</summary>
    public Guid? ReusedEvidenceId { get; init; }

    /// <summary>Named observation tool.</summary>
    public string Tool { get; init; } = string.Empty;

    /// <summary>Named provider of the source evidence.</summary>
    public AgentProvider Provider { get; init; }

    /// <summary>Exact observed deck revision.</summary>
    public Guid DeckRevisionId { get; init; }

    /// <summary>Gets the deck content checksum recorded by the producer, when available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeckHash { get; init; }

    /// <summary>Exact P0 intent revision; no P1 profile in schema v1.</summary>
    public Guid IntentRevisionId { get; init; }

    /// <summary>Normalized parameter fingerprint.</summary>
    public string ParameterHash { get; init; } = string.Empty;

    /// <summary>Observation settings, seed and feature flags.</summary>
    public AgentToolSettings Settings { get; init; } = new();

    /// <summary>Solver version, if applicable.</summary>
    public string? SolverVersion { get; init; }

    /// <summary>Observation time.</summary>
    public DateTimeOffset ObservedAt { get; init; }

    /// <summary>Source content or response fingerprint.</summary>
    public AgentSourceFingerprint Fingerprint { get; init; } = new();

    /// <summary>Distinct observation status, fail closed by default.</summary>
    public AgentEvidenceStatus Status { get; init; } = AgentEvidenceStatus.Blocked;

    /// <summary>Freshness assessment.</summary>
    public AgentEvidenceFreshness Freshness { get; init; }

    /// <summary>Completeness assessment.</summary>
    public AgentEvidenceCompleteness Completeness { get; init; }

    /// <summary>Normalized typed result, absent on failure where appropriate.</summary>
    public T? Result { get; init; }

    /// <summary>Bounded, credential-free diagnostic.</summary>
    public string? Diagnostic { get; init; }

    /// <summary>Bounded failure or truncation warnings.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    /// <summary>Whether results were truncated.</summary>
    public bool Truncated { get; init; }

    /// <summary>Bounded combo inventory when this is a Spellbook observation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentComboInventory? ComboInventory { get; init; }

    /// <summary>Whether this evidence can support assessing a required goal on its own.</summary>
    public bool CanAssessRequiredGoal() =>
        (Status is AgentEvidenceStatus.Available or AgentEvidenceStatus.NoData)
        && Freshness == AgentEvidenceFreshness.Fresh
        && Completeness == AgentEvidenceCompleteness.Complete
        && !Truncated;
}
