namespace DeckFlow.Core.Agent;

/// <summary>
/// User-supplied initialization inputs; no model authority or default budget.
/// </summary>
public sealed record AgentRunInitRequest
{
    /// <summary>Authority of the initialization request.</summary>
    public AgentAuthority Initiator { get; init; }

    /// <summary>Existing parent run seal supplied by the trusted initializer caller, for lineage only. Each initialization starts its own family.</summary>
    public AgentRunSpec? ParentRun { get; init; }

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

    /// <summary>Optional candidate boards in priority order.</summary>
    public IReadOnlyList<AgentCandidateBoard>? CandidateBoards { get; init; }

    /// <summary>Optional normalized name identifying the deck.</summary>
    public string? DeckName { get; init; }

    /// <summary>Canonical card table IDs used to validate candidate boards.</summary>
    public IReadOnlyList<Guid> CanonicalCardIds { get; init; } = Array.Empty<Guid>();

    /// <summary>Tool settings for comparable observations.</summary>
    public AgentToolSettings ToolSettings { get; init; } = new();

    /// <summary>Original canonical quantities and zones.</summary>
    public IReadOnlyList<AgentCardQuantity> InitialDeck { get; init; } = Array.Empty<AgentCardQuantity>();

    /// <summary>Requested candidate source; default is original only.</summary>
    public AgentPoolMode? PoolMode { get; init; }

    /// <summary>Explicit user-approved list of quantities.</summary>
    public IReadOnlyList<AgentCardQuantity> ApprovedPool { get; init; } = Array.Empty<AgentCardQuantity>();

    /// <summary>Explicit user approval for an all-legal pool.</summary>
    public bool ApproveAllLegal { get; init; }

    /// <summary>Path to the required user-written budget file.</summary>
    public string? BudgetFilePath { get; init; }

    /// <summary>An attempted inline override; forbidden.</summary>
    public AgentBudget? BudgetOverride { get; init; }

    /// <summary>Configured knowledge source.</summary>
    public AgentProvider KnowledgeSource { get; init; }

    /// <summary>User-approved provider permissions.</summary>
    public IReadOnlyList<AgentProviderPermission> Providers { get; init; } = Array.Empty<AgentProviderPermission>();

    /// <summary>Explicitly approved proposal limits, if different from mode defaults.</summary>
    public AgentBatchLimits? BatchLimits { get; init; }
}
