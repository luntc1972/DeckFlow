using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

/// <summary>Composes the agent's storage and validation services.</summary>
internal static class AgentValidationComposition
{
    /// <summary>Registers the private run store using the raw data-dir option or MTG_DATA_DIR.</summary>
    public static IServiceCollection AddRunStore(IServiceCollection services, string? dataDirOption = null,
        Func<string, string?>? getEnvironment = null)
    {
        var runRoot = string.IsNullOrWhiteSpace(dataDirOption)
            ? (getEnvironment ?? Environment.GetEnvironmentVariable)("MTG_DATA_DIR")
            : dataDirOption;

        services.AddSingleton<IAgentRunRootProbe, DriveInfoAgentRunRootProbe>();
        services.AddSingleton(TimeProvider.System);
        if (!services.Any(service => service.ServiceType == typeof(IGameChangerCatalogDigestSource)))
        {
            services.AddMemoryCache();
            services.AddDeckFlowBundledDataProviders(AppContext.BaseDirectory);
        }

        return services.AddSingleton(provider => new AgentRunStore(
            runRoot,
            provider.GetRequiredService<IAgentRunRootProbe>(),
            provider.GetRequiredService<TimeProvider>(),
            readGameChangerCatalog: () => ReadGameChangerCatalog(provider)));
    }

    /// <summary>Initializes a run and seals the shipped Game Changer catalog when a cap is requested.</summary>
    public static AgentRunInitResult Initialize(
        IServiceProvider services, AgentRunInitRequest request, IAgentUserBudgetFiles budgetFiles, DateTimeOffset startedAt) =>
        AgentRunInitializer.Initialize(request, budgetFiles, startedAt, () => ReadGameChangerCatalog(services));

    /// <summary>Loads the commander facts into a fresh resolver and creates the run's validator.</summary>
    public static async Task<AgentDeckValidator> CreateValidatorAsync(
        IServiceProvider services,
        IReadOnlyCollection<Guid> commanderCardIds,
        IReadOnlyList<string> canonicalNames,
        CancellationToken cancellationToken = default)
    {
        var commanderFacts = services.GetRequiredService<AgentCommanderFactsResolver>();
        await commanderFacts.LoadAsync(commanderCardIds, cancellationToken);
        return await CreateValidatorAsync(services, commanderFacts, canonicalNames, cancellationToken);
    }

    /// <summary>Creates a validator using the run's loaded commander facts and canonical card names.</summary>
    public static async Task<AgentDeckValidator> CreateValidatorAsync(
        IServiceProvider services,
        IAgentCommanderFacts commanderFacts,
        IReadOnlyList<string> canonicalNames,
        CancellationToken cancellationToken = default)
    {
        var resolver = services.GetService<IModularCardLegalityResolver>();
        IModularCardLegalityCatalog? catalog = resolver is null
            ? null
            : await resolver.ResolveAsync(canonicalNames, cancellationToken);
        return new AgentDeckValidator(commanderFacts, catalog, () => ReadGameChangerCatalog(services));
    }

    internal static GameChangerCatalogSnapshot? ReadGameChangerCatalog(IServiceProvider services)
    {
        try
        {
            return services.GetService<IGameChangerCatalogDigestSource>()?.GetCatalogSnapshot();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
