using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>
/// Schema v1 sealed run intent, per-run identity and user authorization.
/// </summary>
public sealed record AgentRunSpec
{
    /// <summary>Version of the run contract. Version 2 includes a deck name.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Generated run identity.</summary>
    public Guid RunId { get; init; }

    /// <summary>Immediate parent run identity for lineage, or null when there is no parent. Each run has its own family.</summary>
    public Guid? ParentRunId { get; init; }

    /// <summary>Deck editing mode.</summary>
    public AgentMode Mode { get; init; }

    /// <summary>Deck format.</summary>
    public string Format { get; init; } = "commander";

    /// <summary>Canonical command-zone slots.</summary>
    public IReadOnlyList<AgentCommanderSlot> Commanders { get; init; } = Array.Empty<AgentCommanderSlot>();

    /// <summary>Hash of the canonical initial deck.</summary>
    public string InitialDeckHash { get; init; } = string.Empty;

    /// <summary>User-provided initial strategy, not executable.</summary>
    public string? InitialStrategy { get; init; }

    /// <summary>Prioritized user criteria.</summary>
    public IReadOnlyList<AgentGoal> Goals { get; init; } = Array.Empty<AgentGoal>();

    /// <summary>User hard requirements.</summary>
    public AgentConstraints Constraints { get; init; } = new();

    /// <summary>User-confirmed P0 intent.</summary>
    public IReadOnlyList<AgentCardIntent> CardIntents { get; init; } = Array.Empty<AgentCardIntent>();

    /// <summary>Optional candidate boards sealed in priority order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AgentCandidateBoard>? CandidateBoards { get; init; }

    /// <summary>Optional normalized name identifying the deck.</summary>
    [JsonPropertyName("deckName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeckName { get; init; }

    /// <summary>Tool settings for comparable observations.</summary>
    public AgentToolSettings ToolSettings { get; init; } = new();

    /// <summary>Unadjusted castability in schema v1.</summary>
    public AgentCastabilityBasis CastabilityBasis { get; init; } = AgentCastabilityBasis.Unadjusted;

    /// <summary>Sealed candidate pool.</summary>
    public AgentPoolSeal Pool { get; init; } = new();

    /// <summary>Immutable user authorization and budget provenance.</summary>
    public AgentRunAuthorization Authorization { get; init; } = new();

    internal bool IsRemovalsOnly() => Mode == AgentMode.Trim || Pool.RemovalsOnly;

    internal bool HasValidSchema() => DeckName is null
        ? SchemaVersion == 1
        : SchemaVersion == 2 && AgentDeckName.IsValid(DeckName);
}
