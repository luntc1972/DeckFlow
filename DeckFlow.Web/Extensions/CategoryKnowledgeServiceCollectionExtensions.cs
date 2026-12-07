using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Web.Extensions;

/// <summary>
/// DI registration extension for category knowledge.
/// </summary>
public static class CategoryKnowledgeServiceCollectionExtensions
{
    /// <summary>
    /// Registers the category knowledge repository.
    /// </summary>
    public static IServiceCollection AddDeckFlowCategoryKnowledge(this IServiceCollection services, IWebHostEnvironment environment)
    {
        services.AddSingleton(_ =>
            new CategoryKnowledgeRepository(
                DeckFlowDatabaseConnectionFactory.CreateCategoryKnowledgeConnection(environment)));
        return services;
    }

    /// <summary>Registers the composite category knowledge store as a singleton.</summary>
    public static IServiceCollection AddCategoryKnowledgeStore(this IServiceCollection services)
    {
        return services.AddSingleton<ICategoryKnowledgeStore, CategoryKnowledgeStore>();
    }

    /// <summary>Forwards each role to the existing composite singleton.</summary>
    public static IServiceCollection AddCategoryKnowledgeRoleForwarding(this IServiceCollection services)
    {
        services.AddSingleton<ICategoryKnowledgeReader>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        services.AddSingleton<ICategoryObservationWriter>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        services.AddSingleton<IHarvestJobStore>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        services.AddSingleton<IHarvestStatsStore>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        return services;
    }
}
