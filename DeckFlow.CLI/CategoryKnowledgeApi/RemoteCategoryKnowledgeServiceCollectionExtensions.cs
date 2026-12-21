using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Wires a CLI container to read category knowledge from the site's keyed API instead of a database.
/// </summary>
public static class RemoteCategoryKnowledgeServiceCollectionExtensions
{
    /// <summary>
    /// Registers the HTTP reader, a no-op writer, the run health latch and the preflight. Deliberately registers no
    /// <see cref="ICategoryKnowledgeStore"/>, <see cref="IHarvestJobStore"/> or <see cref="IHarvestStatsStore"/>:
    /// anything that needs them must fail to resolve rather than silently write locally.
    /// </summary>
    /// <param name="services">CLI service collection.</param>
    /// <param name="options">Base URL and owner key, usually from <see cref="CategoryKnowledgeApiClientOptions.FromEnvironment"/>.</param>
    public static IServiceCollection AddRemoteCategoryKnowledge(this IServiceCollection services, CategoryKnowledgeApiClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddCategoryKnowledgeApiPipeline();
        services.AddSingleton(options);
        services.TryAddSingleton<ICategoryKnowledgeHealth, CategoryKnowledgeHealth>();
        services.AddSingleton<ICategoryKnowledgeReader, CategoryKnowledgeHttpReader>();
        services.AddSingleton<ICategoryObservationWriter, NoOpCategoryObservationWriter>();
        services.AddSingleton<CategoryKnowledgePreflight>();
        return services;
    }
}
