using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.Manabase;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Extensions;

/// <summary>Registers providers for bundled data files independently of the web host.</summary>
public static class BundledDataProviderServiceCollectionExtensions
{
    /// <summary>Registers bundled-data providers using the supplied content root.</summary>
    public static IServiceCollection AddDeckFlowBundledDataProviders(this IServiceCollection services, string contentRootPath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        services.AddSingleton<ICedhLandBaselineProvider>(sp => new CedhLandBaselineProvider(
            CedhLandBaselineProvider.DataFilePathFor(contentRootPath),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<CedhLandBaselineProvider>>()));
        services.AddSingleton<IManabaseBaselineProvider>(sp => new ManabaseBaselineProvider(
            ManabaseBaselineProvider.DataFilePathFor(contentRootPath),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<ManabaseBaselineProvider>>()));
        services.AddSingleton<IGameChangerCatalogService>(sp => new GameChangerCatalogService(
            GameChangerCatalogService.DataFilePathFor(contentRootPath),
            sp.GetRequiredService<IMemoryCache>()));
        return services;
    }
}
