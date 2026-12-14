using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Harvest;
using DeckFlow.Web.Services.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
        ArgumentNullException.ThrowIfNull(environment);
        return services.AddDeckFlowCategoryKnowledge(environment.ContentRootPath);
    }

    /// <summary>Registers the category knowledge repository using the supplied content root.</summary>
    public static IServiceCollection AddDeckFlowCategoryKnowledge(this IServiceCollection services, string contentRootPath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        services.AddSingleton(serviceProvider =>
            new CategoryKnowledgeRepository(
                DeckFlowDatabaseConnectionFactory.CreateCategoryKnowledgeConnection(contentRootPath),
                serviceProvider.GetService<ILoggerFactory>()?.CreateLogger<CategoryKnowledgeRepository>()));
        return services;
    }

    /// <summary>Registers the composite category knowledge store as a singleton.</summary>
    public static IServiceCollection AddCategoryKnowledgeStore(this IServiceCollection services)
    {
        return services.AddSingleton<ICategoryKnowledgeStore, CategoryKnowledgeStore>();
    }

    /// <summary>Registers the composite category knowledge store using the supplied content root.</summary>
    public static IServiceCollection AddCategoryKnowledgeStore(this IServiceCollection services, string contentRootPath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        return services.AddSingleton<ICategoryKnowledgeStore>(sp => new CategoryKnowledgeStore(
            contentRootPath,
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<CategoryKnowledgeStore>>(),
            sp.GetService<IOptions<HarvestRetentionOptions>>(),
            sp.GetService<RenderDiskHeadroomProbe>()));
    }

    /// <summary>Forwards each role to the existing composite singleton.</summary>
    public static IServiceCollection AddCategoryKnowledgeRoleForwarding(this IServiceCollection services)
    {
        services.AddSingleton<ICategoryKnowledgeReader>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        services.AddSingleton<ICategoryObservationWriter>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        services.AddSingleton<IHarvestJobStore>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        services.AddSingleton<IBoardRoleSummaryMaintenance>(sp => (IBoardRoleSummaryMaintenance)sp.GetRequiredService<ICategoryKnowledgeStore>());
        services.AddSingleton<IHarvestStatsStore>(sp => sp.GetRequiredService<ICategoryKnowledgeStore>());
        return services;
    }
}
