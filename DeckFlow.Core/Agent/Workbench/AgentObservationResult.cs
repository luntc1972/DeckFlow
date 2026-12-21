using System.Text.Json;

namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries evidence metadata and the tool-specific payload.</summary>
public sealed record AgentObservationResult
{
    /// <summary>Gets the observation tool.</summary>
    public required AgentObservationTool Tool { get; init; }

    /// <summary>Gets the evidence source from data.provider.</summary>
    public required AgentProvider Provider { get; init; }

    /// <summary>Gets the exact observed deck revision ID.</summary>
    public required Guid RevisionId { get; init; }

    /// <summary>Gets the evidence status.</summary>
    public AgentEvidenceStatus Status { get; init; }

    /// <summary>Gets evidence completeness.</summary>
    public AgentEvidenceCompleteness Completeness { get; init; }

    /// <summary>Gets evidence freshness.</summary>
    public AgentEvidenceFreshness Freshness { get; init; }

    /// <summary>Gets whether evidence was reused from the cache.</summary>
    public bool IsCached { get; init; }

    /// <summary>Gets the timestamp reported by the evidence.</summary>
    public DateTimeOffset MeasuredAt { get; init; }

    /// <summary>Gets whether the observation is provisional.</summary>
    public bool IsProvisional { get; init; }

    /// <summary>Gets the opaque structured payload. Typed per-tool payloads are a wiring-time addition.</summary>
    public JsonElement Payload { get; init; }
}
