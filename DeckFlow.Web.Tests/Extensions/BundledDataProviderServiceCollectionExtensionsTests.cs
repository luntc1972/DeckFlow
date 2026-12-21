using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Manabase;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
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
        foreach (var type in new[] { typeof(ICedhLandBaselineProvider), typeof(IManabaseBaselineProvider), typeof(IRoleFloorBaselineProvider), typeof(ICommanderStapleProvider), typeof(IOracleTagRoleIndexProvider) })
        {
            Assert.Equal(ServiceLifetime.Singleton, Assert.Single(services, x => x.ServiceType == type).Lifetime);
        }

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<ICedhLandBaselineProvider>());
        Assert.NotNull(provider.GetRequiredService<IRoleFloorBaselineProvider>());
        Assert.NotNull(provider.GetRequiredService<ICommanderStapleProvider>());
        Assert.NotNull(provider.GetRequiredService<IManabaseBaselineProvider>().TryGetBracketBaseline(4));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Register_UsesWebHostContentRoot(bool hasBundledData)
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddDeckFlowBundledDataProviders();
        var root = hasBundledData ? AppContext.BaseDirectory : Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        services.AddSingleton<IWebHostEnvironment>(new StubWebHostEnvironment(root));

        using var provider = services.BuildServiceProvider();
        var cedh = provider.GetRequiredService<ICedhLandBaselineProvider>();
        var manabase = provider.GetRequiredService<IManabaseBaselineProvider>();
        Assert.Equal(hasBundledData, cedh.TryGetBaseline(["Kinnan, Bonder Prodigy"], out _, out _, out _, out _));
        if (hasBundledData)
        {
            Assert.NotNull(manabase.TryGetBracketBaseline(4));
        }
        else
        {
            Assert.Null(manabase.TryGetBracketBaseline(4));
        }
    }

    [Fact]
    public void Register_WithPackagedFallback_UsesPackagedFileWhenContentRootLacksIt()
    {
        var emptyRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddDeckFlowBundledDataProviders(usePackagedBaseDirectoryFallback: true);
        services.AddSingleton<IWebHostEnvironment>(new StubWebHostEnvironment(emptyRoot));

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<IManabaseBaselineProvider>().TryGetBracketBaseline(4));
        Assert.True(provider.GetRequiredService<ICedhLandBaselineProvider>().TryGetBaseline(["Kinnan, Bonder Prodigy"], out _, out _, out _, out _));
    }

    [Fact]
    public void Register_WithPackagedFallback_PrefersExistingContentRootFile()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var rootFile = ManabaseBaselineProvider.DataFilePathFor(root);
        Directory.CreateDirectory(Path.GetDirectoryName(rootFile)!);
        File.WriteAllText(rootFile, "{}");
        try
        {
            var services = new ServiceCollection();
            services.AddMemoryCache();
            services.AddDeckFlowBundledDataProviders(usePackagedBaseDirectoryFallback: true);
            services.AddSingleton<IWebHostEnvironment>(new StubWebHostEnvironment(root));

            using var provider = services.BuildServiceProvider();
            // Why: the packaged copy would return a baseline, so null proves the root file won.
            Assert.Null(provider.GetRequiredService<IManabaseBaselineProvider>().TryGetBracketBaseline(4));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Register_ExplicitContentRoot_DoesNotFallBackToPackagedFiles()
    {
        var emptyRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddDeckFlowBundledDataProviders(emptyRoot);

        using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetRequiredService<IManabaseBaselineProvider>().TryGetBracketBaseline(4));
    }

    [Fact]
    public void DataFilePaths_MatchBundledPaths()
    {
        var root = AppContext.BaseDirectory;
        Assert.Equal(Path.Combine(root, "Data", "cedh-land-baseline", "latest.json"), CedhLandBaselineProvider.DataFilePathFor(root));
        Assert.Equal(Path.Combine(root, "Data", "manabase-baseline", "latest.json"), ManabaseBaselineProvider.DataFilePathFor(root));
        Assert.Equal(Path.Combine(root, "Data", "role-floor-baseline", "latest.json"), RoleFloorBaselineProvider.DataFilePathFor(root));
        Assert.Equal(Path.Combine(root, "Data", "commander-staples", "latest.json"), CommanderStapleProvider.DataFilePathFor(root));
        Assert.Equal(Path.Combine(root, "Data", "oracle-tag-role-index", "latest.json"), OracleTagRoleIndexProvider.DataFilePathFor(root));
    }

    [Fact]
    public void Register_RejectsInvalidContentRoot()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => services.AddDeckFlowBundledDataProviders(null!));
        Assert.Throws<ArgumentException>(() => services.AddDeckFlowBundledDataProviders(" "));
    }

    private sealed class StubWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = contentRootPath;

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string ApplicationName { get; set; } = "DeckFlow.Web.Tests";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = contentRootPath;

        public string EnvironmentName { get; set; } = Environments.Production;
    }
}
