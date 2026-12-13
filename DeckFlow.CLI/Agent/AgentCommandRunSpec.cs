using System.Security.Cryptography;
using System.Text.Json;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record AgentCommandRunSpec
{
    /// <summary>Gets the version of the user run specification.</summary>
    public required int SchemaVersion { get; init; }
    /// <summary>Gets an existing run ID for a duplicate initialization check.</summary>
    public Guid? RunId { get; init; }
    /// <summary>Gets the mode requested by the user.</summary>
    public required AgentMode Mode { get; init; }
    /// <summary>Gets the format requested by the user.</summary>
    public string Format { get; init; } = "commander";
    /// <summary>Gets the canonical commander IDs and their command-zone slots.</summary>
    public required IReadOnlyList<AgentCommanderSlot> Commanders { get; init; }
    /// <summary>Gets the strategy supplied with the initial deck.</summary>
    public string? InitialStrategy { get; init; }
    /// <summary>Gets the goals to seal for the run.</summary>
    public IReadOnlyList<AgentGoal> Goals { get; init; } = [];
    /// <summary>Gets the deck constraints to seal for the run.</summary>
    public AgentConstraints Constraints { get; init; } = new();
    /// <summary>Gets the user-confirmed card intents.</summary>
    public IReadOnlyList<AgentCardIntent> CardIntents { get; init; } = [];
    /// <summary>Gets the tool settings to seal for the run.</summary>
    public AgentToolSettings ToolSettings { get; init; } = new();
    /// <summary>Gets the canonical card quantities and zones for the initial deck.</summary>
    public required IReadOnlyList<AgentCardQuantity> InitialDeck { get; init; }
    /// <summary>Gets the candidate pool mode requested by the user.</summary>
    public AgentPoolMode? PoolMode { get; init; }
    /// <summary>Gets the approved pool quantities and zones.</summary>
    public IReadOnlyList<AgentCardQuantity> ApprovedPool { get; init; } = [];
    /// <summary>Gets whether the user approved the all-legal pool.</summary>
    public bool ApproveAllLegal { get; init; }
    /// <summary>Gets the knowledge source authorized by the user.</summary>
    public required AgentProvider KnowledgeSource { get; init; }
    /// <summary>Gets the provider permissions authorized by the user.</summary>
    public IReadOnlyList<AgentProviderPermission> Providers { get; init; } = [];
    /// <summary>Gets optional limits on the size of a change set.</summary>
    public AgentBatchLimits? BatchLimits { get; init; }
    /// <summary>Gets the canonical card names keyed by card ID.</summary>
    public required IReadOnlyDictionary<Guid, CardIdentity> CanonicalCards { get; init; }

    internal sealed record CardIdentity
    {
        /// <summary>Gets the canonical card name.</summary>
        public required string Name { get; init; }
    }

    private string ComputeInitialDeckHash()
    {
        // Match AgentRunStore.RevisionContentHash: ordinal JSON property order and original entry order.
        var entries = InitialDeck.Select(entry => new
        {
            entry.CardId,
            entry.Quantity,
            entry.Zone,
        });
        var json = JsonSerializer.SerializeToUtf8Bytes(entries, AgentCommandJson.Stored);
        return Convert.ToHexStringLower(SHA256.HashData(json));
    }

    internal AgentRunInitRequest ToRequest(string budgetPath) => new()
    {
        Initiator = AgentAuthority.User,
        Mode = Mode,
        Format = Format,
        Commanders = Commanders,
        InitialDeckHash = ComputeInitialDeckHash(),
        InitialStrategy = InitialStrategy,
        Goals = Goals,
        Constraints = Constraints,
        CardIntents = CardIntents,
        ToolSettings = ToolSettings,
        InitialDeck = InitialDeck,
        PoolMode = PoolMode,
        ApprovedPool = ApprovedPool,
        ApproveAllLegal = ApproveAllLegal,
        BudgetFilePath = budgetPath,
        KnowledgeSource = KnowledgeSource,
        Providers = Providers,
        BatchLimits = BatchLimits
    };
}
