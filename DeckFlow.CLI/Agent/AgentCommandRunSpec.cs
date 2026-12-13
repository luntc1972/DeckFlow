using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record AgentCommandRunSpec
{
    public required int SchemaVersion { get; init; }
    public Guid? RunId { get; init; }
    public required AgentMode Mode { get; init; }
    public string Format { get; init; } = "commander";
    public required IReadOnlyList<AgentCommanderSlot> Commanders { get; init; }
    public required string InitialDeckHash { get; init; }
    public string? InitialStrategy { get; init; }
    public IReadOnlyList<AgentGoal> Goals { get; init; } = [];
    public AgentConstraints Constraints { get; init; } = new();
    public IReadOnlyList<AgentCardIntent> CardIntents { get; init; } = [];
    public AgentToolSettings ToolSettings { get; init; } = new();
    public required IReadOnlyList<AgentCardQuantity> InitialDeck { get; init; }
    public AgentPoolMode? PoolMode { get; init; }
    public IReadOnlyList<AgentCardQuantity> ApprovedPool { get; init; } = [];
    public bool ApproveAllLegal { get; init; }
    public required AgentProvider KnowledgeSource { get; init; }
    public IReadOnlyList<AgentProviderPermission> Providers { get; init; } = [];
    public AgentBatchLimits? BatchLimits { get; init; }
    public required IReadOnlyDictionary<Guid, AgentCommandCardCatalog.Card> CanonicalCards { get; init; }

    internal AgentRunInitRequest ToRequest(string budgetPath) => new()
    {
        Initiator = AgentAuthority.User,
        Mode = Mode,
        Format = Format,
        Commanders = Commanders,
        InitialDeckHash = InitialDeckHash,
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
