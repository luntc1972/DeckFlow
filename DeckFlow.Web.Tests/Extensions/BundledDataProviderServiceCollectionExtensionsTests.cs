using DeckFlow.Core.Bracket;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.Manabase;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests.Extensions;

public sealed class BundledDataProviderServiceCollectionExtensionsTests
{
    [Fact]
    public void Register_UsesContentRootWithoutHostEnvironment()
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddDeckFlowBundledDataProviders(AppContext.BaseDirectory);

        Assert.DoesNotContain(services, x => x.ServiceType == typeof(IWebHostEnvironment));
        foreach (var type in new[] { typeof(ICedhLandBaselineProvider), typeof(IManabaseBaselineProvider), typeof(IGameChangerCatalogService) })
        {
            Assert.Equal(ServiceLifetime.Singleton, Assert.Single(services, x => x.ServiceType == type).Lifetime);
        }

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<ICedhLandBaselineProvider>());
        Assert.NotNull(provider.GetRequiredService<IManabaseBaselineProvider>().TryGetBracketBaseline(4));
        Assert.NotEmpty(provider.GetRequiredService<IGameChangerCatalogService>().GetCatalog().GameChangers);
    }

    [Fact]
    public void DataFilePaths_MatchBundledPaths()
    {
        var root = AppContext.BaseDirectory;
        Assert.Equal(Path.Combine(root, "Data", "cedh-land-baseline", "latest.json"), CedhLandBaselineProvider.DataFilePathFor(root));
        Assert.Equal(Path.Combine(root, "Data", "manabase-baseline", "latest.json"), ManabaseBaselineProvider.DataFilePathFor(root));
        Assert.Equal(Path.Combine(root, "Data", "bracket-data.json"), GameChangerCatalogService.DataFilePathFor(root));
    }

    [Fact]
    public void Register_RejectsInvalidContentRoot()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => services.AddDeckFlowBundledDataProviders(null!));
        Assert.Throws<ArgumentException>(() => services.AddDeckFlowBundledDataProviders(" "));
    }
}
