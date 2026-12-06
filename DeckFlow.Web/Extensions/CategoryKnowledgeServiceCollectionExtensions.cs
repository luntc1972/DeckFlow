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
    /// Registers the category knowledge repository independently of creator style.
    /// </summary>
    public static IServiceCollection AddDeckFlowCategoryKnowledge(this IServiceCollection services, IWebHostEnvironment environment)
    {
        services.AddSingleton(_ =>
            new CategoryKnowledgeRepository(
                DeckFlowDatabaseConnectionFactory.CreateCategoryKnowledgeConnection(environment)));
        return services;
    }
}
