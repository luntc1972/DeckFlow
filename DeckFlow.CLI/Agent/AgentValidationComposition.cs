using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

/// <summary>Composes an agent validator with the host's optional legality lookup.</summary>
internal static class AgentValidationComposition
{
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
        return new AgentDeckValidator(commanderFacts, catalog);
    }
}
