using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Mirrors the complete draft run-spec JSON accepted by agent init.</summary>
public sealed record AgentWorkbenchRunSpec
{
    /// <summary>Gets the run-spec schema version.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>Gets the optional owner-supplied run ID.</summary>
    public Guid? RunId { get; init; }

    /// <summary>Gets the requested run mode. The draft tool writes Analyze.</summary>
    public required AgentMode Mode { get; init; }

    /// <summary>Gets the deck format.</summary>
    public string Format { get; init; } = "commander";

    /// <summary>Gets the commander slots.</summary>
    public required IReadOnlyList<AgentCommanderSlot> Commanders { get; init; }

    /// <summary>Gets the initial strategy as untrusted text.</summary>
    public string? InitialStrategy { get; init; }

    /// <summary>Gets the goals.</summary>
    public IReadOnlyList<AgentGoal> Goals { get; init; } = [];

    /// <summary>Gets the run constraints.</summary>
    public AgentConstraints Constraints { get; init; } = new();

    /// <summary>Gets the initial card intents.</summary>
    public IReadOnlyList<AgentCardIntent> CardIntents { get; init; } = [];

    /// <summary>Gets the imported candidate boards.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AgentCandidateBoard>? CandidateBoards { get; init; }

    /// <summary>Optional normalized name identifying the deck.</summary>
    [JsonPropertyName("deckName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeckName { get; init; }

    /// <summary>Gets the proposed tool settings.</summary>
    public AgentToolSettings ToolSettings { get; init; } = new();

    /// <summary>Gets the initial deck quantities and zones.</summary>
    public required IReadOnlyList<AgentCardQuantity> InitialDeck { get; init; }

    /// <summary>Gets the optional requested pool mode.</summary>
    public AgentPoolMode? PoolMode { get; init; }

    /// <summary>Gets the approved pool quantities and zones.</summary>
    public IReadOnlyList<AgentCardQuantity> ApprovedPool { get; init; } = [];

    /// <summary>Gets whether the owner approved the all-legal pool.</summary>
    public bool ApproveAllLegal { get; init; }

    /// <summary>Gets the proposed knowledge source.</summary>
    public required AgentProvider KnowledgeSource { get; init; }

    /// <summary>Gets the provider permissions.</summary>
    public IReadOnlyList<AgentProviderPermission> Providers { get; init; } = [];

    /// <summary>Gets optional change-set limits.</summary>
    public AgentBatchLimits? BatchLimits { get; init; }

    /// <summary>Gets canonical identities validated against the deck and commanders.</summary>
    public required IReadOnlyDictionary<Guid, AgentWorkbenchCardIdentity> CanonicalCards { get; init; }
}
