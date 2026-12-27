namespace DeckFlow.Core.Agent;

/// <summary>
/// User authorization binding a run family to its immutable input and ceilings.
/// </summary>
public sealed record AgentRunAuthorization
{
    /// <summary>Identity shared by all invocations of this authorized run.</summary>
    public Guid RunFamilyId { get; init; }

    /// <summary>User authority, not model authorship.</summary>
    public AgentAuthority AuthorizedBy { get; init; }

    /// <summary>Initial input content fingerprint.</summary>
    public string InputHash { get; init; } = string.Empty;

    /// <summary>Authorized mode.</summary>
    public AgentMode Mode { get; init; }

    /// <summary>Authorized candidate source and quantities.</summary>
    public AgentPoolSeal Pool { get; init; } = new();

    /// <summary>User budget and deadline seal.</summary>
    public AgentBudgetSeal Budget { get; init; } = new();

    /// <summary>Named configured knowledge provider.</summary>
    public AgentProvider KnowledgeSource { get; init; }

    /// <summary>Allowed provider data and paths.</summary>
    public IReadOnlyList<AgentProviderPermission> Providers { get; init; } = Array.Empty<AgentProviderPermission>();

    /// <summary>Approved per-proposal change limits.</summary>
    public AgentBatchLimits BatchLimits { get; init; } = new();

    /// <summary>Checks the outbound CardName permissions used by Spellbook observation.</summary>
    public static bool AllowsSpellbookObservation(IReadOnlyList<AgentProviderPermission> providers) =>
        AllowsProviderData(providers, AgentProvider.Spellbook, AgentProviderData.CardName)
        && AllowsProviderData(providers, AgentProvider.Scryfall, AgentProviderData.CardName);

    /// <summary>Checks whether a provider may receive commander names or card names.</summary>
    public static bool AllowsCommanderNames(IReadOnlyList<AgentProviderPermission> providers, AgentProvider provider) =>
        providers.Any(permission => permission.Provider == provider
            && (permission.AllowedData.Contains(AgentProviderData.CommanderName) || permission.AllowedData.Contains(AgentProviderData.CardName)));

    /// <summary>Lets CLI callers check whether a provider is authorized for a specific kind of data.</summary>
    public static bool AllowsProviderData(
        IReadOnlyList<AgentProviderPermission> providers,
        AgentProvider provider,
        AgentProviderData data) =>
        providers.Any(permission => permission.Provider == provider && permission.AllowedData.Contains(data));
}
