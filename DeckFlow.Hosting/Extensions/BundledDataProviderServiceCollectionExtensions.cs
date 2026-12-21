using DeckFlow.Web.Services.Scryfall;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;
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
        return AddBundledDataProviders(services, _ => contentRootPath, null);
    }

    /// <summary>Registers bundled-data providers using the web host's content root.</summary>
    public static IServiceCollection AddDeckFlowBundledDataProviders(this IServiceCollection services) =>
        services.AddDeckFlowBundledDataProviders(usePackagedBaseDirectoryFallback: false);

    /// <summary>
    /// Registers bundled-data providers using the web host's content root, falling back per asset to the
    /// packaged application base directory when the file is absent from the host content root.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="usePackagedBaseDirectoryFallback">Enables the per-asset packaged fallback.</param>
    public static IServiceCollection AddDeckFlowBundledDataProviders(this IServiceCollection services, bool usePackagedBaseDirectoryFallback)
    {
        ArgumentNullException.ThrowIfNull(services);
        return AddBundledDataProviders(
            services,
            sp => sp.GetRequiredService<IHostEnvironment>().ContentRootPath,
            usePackagedBaseDirectoryFallback ? AppContext.BaseDirectory : null);
    }

    // Why: an existing content-root file always wins; the packaged copy is consulted only when it is absent.
    private static string ResolveDataFile(string contentRootPath, string? packagedBaseDirectory, Func<string, string> dataFilePathFor)
    {
        var rootPath = dataFilePathFor(contentRootPath);
        if (packagedBaseDirectory is null || File.Exists(rootPath))
        {
            return rootPath;
        }

        var packagedPath = dataFilePathFor(packagedBaseDirectory);
        return File.Exists(packagedPath) ? packagedPath : rootPath;
    }

    private static IServiceCollection AddBundledDataProviders(
        IServiceCollection services,
        Func<IServiceProvider, string> getContentRootPath,
        string? packagedBaseDirectory)
    {
        services.AddSingleton<ICedhLandBaselineProvider>(sp => new CedhLandBaselineProvider(
            ResolveDataFile(getContentRootPath(sp), packagedBaseDirectory, CedhLandBaselineProvider.DataFilePathFor),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<CedhLandBaselineProvider>>()));
        services.AddSingleton<IManabaseBaselineProvider>(sp => new ManabaseBaselineProvider(
            ResolveDataFile(getContentRootPath(sp), packagedBaseDirectory, ManabaseBaselineProvider.DataFilePathFor),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<ManabaseBaselineProvider>>()));
        services.AddSingleton<IRoleFloorBaselineProvider>(sp => new RoleFloorBaselineProvider(
            ResolveDataFile(getContentRootPath(sp), packagedBaseDirectory, RoleFloorBaselineProvider.DataFilePathFor),
            sp.GetRequiredService<IMemoryCache>(),
            sp.GetService<ILogger<RoleFloorBaselineProvider>>()));
        services.AddSingleton<ICommanderStapleProvider>(sp => new CommanderStapleProvider(
            ResolveDataFile(getContentRootPath(sp), packagedBaseDirectory, CommanderStapleProvider.DataFilePathFor),
            sp.GetService<ILogger<CommanderStapleProvider>>()));
        services.AddSingleton<IOracleTagRoleIndexProvider>(sp => new OracleTagRoleIndexProvider(
            ResolveDataFile(getContentRootPath(sp), packagedBaseDirectory, OracleTagRoleIndexProvider.DataFilePathFor),
            sp.GetService<ILogger<OracleTagRoleIndexProvider>>()));
        return AddDeckFlowOracleTagCardIndex(services,
            sp => ResolveDataFile(getContentRootPath(sp), packagedBaseDirectory, OracleTagCardIndexProvider.DataFilePathFor));
    }

    /// <summary>Registers the oracle-tag card index using the supplied file path.</summary>
    public static IServiceCollection AddDeckFlowOracleTagCardIndex(this IServiceCollection services, string indexPath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexPath);
        return AddDeckFlowOracleTagCardIndex(services, _ => indexPath);
    }

    /// <summary>Registers the oracle-tag card index provider using a path resolved from the service provider.</summary>
    public static IServiceCollection AddDeckFlowOracleTagCardIndex(this IServiceCollection services, Func<IServiceProvider, string> getIndexPath)
    {
        return services.AddSingleton(sp => new OracleTagCardIndexProvider(
            getIndexPath(sp),
            sp.GetService<ILogger<OracleTagCardIndexProvider>>()));
    }
}
