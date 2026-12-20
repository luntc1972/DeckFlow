using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>Observation evidence shown in the Workbench evaluation panel.</summary>
/// <param name="Tool">The tool that produced the observation.</param>
/// <param name="Source">The provider that supplied the observation.</param>
/// <param name="ObservedRevisionId">The identifier of the revision that was measured.</param>
/// <param name="Status">The outcome of the observation.</param>
/// <param name="Freshness">How current the observation is.</param>
/// <param name="Completeness">How much of the requested evidence the observation contains.</param>
/// <param name="IsCached">Whether the result came from cached evidence.</param>
/// <param name="ObservedAt">When the observation was measured.</param>
/// <param name="IsProvisional">Whether the provider marked the evidence provisional.</param>
public sealed record AgentEvidenceItem(
    string Tool,
    AgentProvider Source,
    Guid ObservedRevisionId,
    AgentEvidenceStatus Status,
    AgentEvidenceFreshness Freshness,
    AgentEvidenceCompleteness Completeness,
    bool IsCached,
    DateTimeOffset ObservedAt,
    bool IsProvisional)
{
    /// <summary>Gets the display label of the revision measured by this observation, when known.</summary>
    public string? ObservedRevisionLabel { get; init; }

    /// <summary>Gets the tool identity used when matching evidence to an operation.</summary>
    public AgentObservationTool ObservationTool { get; init; }

    /// <summary>Optional display text for the observation timestamp.</summary>
    public string? ObservedAtLabel { get; init; }
}
