using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Scryfall;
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
        return AddBundledDataProviders(services, _ => contentRootPath);
    }

    /// <summary>Registers bundled-data providers using the web host's content root.</summary>
    public static IServiceCollection AddDeckFlowBundledDataProviders(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return AddBundledDataProviders(services, sp => sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath);
    }

    /// <summary>Registers the oracle-tag card index using the supplied file path.</summary>
    public static IServiceCollection AddDeckFlowOracleTagCardIndex(this IServiceCollection services, string indexPath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexPath);
        return AddDeckFlowOracleTagCardIndex(services, _ => indexPath);
    }

    private static IServiceCollection AddBundledDataProviders(IServiceCollection services, Func<IServiceProvider, string> getContentRootPath)
    {
        services.AddSingleton<ICedhLandBaselineProvider>(sp => new CedhLandBaselineProvider(
            CedhLandBaselineProvider.DataFilePathFor(getContentRootPath(sp)),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<CedhLandBaselineProvider>>()));
        services.AddSingleton<IManabaseBaselineProvider>(sp => new ManabaseBaselineProvider(
            ManabaseBaselineProvider.DataFilePathFor(getContentRootPath(sp)),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<ManabaseBaselineProvider>>()));
        services.AddSingleton<IRoleFloorBaselineProvider>(sp => new RoleFloorBaselineProvider(
            RoleFloorBaselineProvider.DataFilePathFor(getContentRootPath(sp)),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<RoleFloorBaselineProvider>>()));
        services.AddSingleton<ICommanderStapleProvider>(sp => new CommanderStapleProvider(
            CommanderStapleProvider.DataFilePathFor(getContentRootPath(sp)),
            sp.GetService<ILogger<CommanderStapleProvider>>()));
        services.AddSingleton<IOracleTagRoleIndexProvider>(sp => new OracleTagRoleIndexProvider(
            OracleTagRoleIndexProvider.DataFilePathFor(getContentRootPath(sp)),
            sp.GetService<ILogger<OracleTagRoleIndexProvider>>()));
        return AddDeckFlowOracleTagCardIndex(services,
            sp => OracleTagCardIndexProvider.DataFilePathFor(getContentRootPath(sp)));
    }

    /// <summary>Registers the Oracle Tag card index provider using a path resolved from the service provider.</summary>
    public static IServiceCollection AddDeckFlowOracleTagCardIndex(this IServiceCollection services, Func<IServiceProvider, string> getIndexPath)
    {
        return services.AddSingleton(sp => new OracleTagCardIndexProvider(
            getIndexPath(sp),
            sp.GetService<ILogger<OracleTagCardIndexProvider>>()));
    }
}
