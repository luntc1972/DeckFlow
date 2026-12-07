using System.Reflection;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Parsing;
using DeckFlow.Core.Storage;
using DeckFlow.Studio.Extensions;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Http;
using DeckFlow.Studio.Services.CreatorStyle;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

[Collection("AdminEnvSerial")]
public sealed class CreatorToolsRegistrationTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    public CreatorToolsRegistrationTests() => Directory.CreateDirectory(_dataDirectory);

    [Fact]
    public void AddStudioCreatorTools_ResolvesPacketServiceCrawlerAndProfileBuilder()
    {
        using var provider = CreateServices().BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        Assert.NotNull(services.GetRequiredService<ICreatorStylePacketService>());
        Assert.NotNull(services.GetRequiredService<CreatorProfileDeckCrawler>());
        Assert.NotNull(services.GetRequiredService<MeasuredStyleProfileBuilder>());
        Assert.NotNull(services.GetRequiredService<IDeckEntryLoader>());
        Assert.NotNull(services.GetRequiredService<IMoxfieldDeckImporter>());
        Assert.NotNull(services.GetRequiredService<IArchidektDeckImporter>());
    }

    [Fact]
    public async Task AddStudioCreatorTools_ReusesStudioSuppressionRegistrations()
    {
        var services = CreateServices();
        foreach (var type in new[] { typeof(ICreatorSuppressionStore), typeof(ICreatorIdentityResolver), typeof(IContentSourceStore), typeof(IContentSiteIndexStore) })
            Assert.Single(services, service => service.ServiceType == type);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        var suppression = provider.GetRequiredService<ICreatorSuppressionStore>();
        var resolver = provider.GetRequiredService<ICreatorIdentityResolver>();
        await suppression.SuppressAsync("test-slug", [], "test", DateTimeOffset.UtcNow, null);
        var fresh = new CreatorSuppressionStore(RelationalDatabaseConnection.FromSqlitePath(Path.Combine(_dataDirectory, "content-kb.db")));
        Assert.Contains(await fresh.ListAsync(), row => row.Slug == "test-slug");
        AssertStore(provider.GetRequiredService<ICreatorDeckCacheStore>(), suppression, resolver);
        AssertStore(provider.GetRequiredService<ICreatorStyleProfileStore>(), suppression, resolver);
    }

    [Fact]
    public void CreatorStores_IgnorePostgresProvider_UseLocalSqlite()
    {
        var prior = Environment.GetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER");
        try
        {
            Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER", "Postgres");
            using var provider = CreateServices().BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
            foreach (var store in new object[] { provider.GetRequiredService<ICreatorDeckCacheStore>(), provider.GetRequiredService<ICreatorProfileSourceStore>() })
            {
                var connection = Assert.IsType<RelationalDatabaseConnection>(ReadField(store, "_connectionInfo"));
                Assert.True(connection.IsSqlite);
                Assert.Equal(Path.Combine(_dataDirectory, "creator-deck-cache.db"), new SqliteConnectionStringBuilder(connection.ConnectionString).DataSource);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER", prior);
        }
    }

    [Fact]
    public void AddStudioCreatorTools_CategoryKnowledgeRepository_UsesParentDatabase()
    {
        var services = new ServiceCollection();
        services.AddStudioCreatorTools(Path.Combine(_dataDirectory, "studio"));

        using var provider = services.BuildServiceProvider();
        var repository = provider.GetRequiredService<CategoryKnowledgeRepository>();

        Assert.Equal(Path.Combine(_dataDirectory, "category-knowledge.db"), repository.DatabasePath);
    }

    private ServiceCollection CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddStudioContentKbStores(Path.Combine(_dataDirectory, "content-kb.db"));
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowScryfallServices();
        services.AddTransient<MoxfieldParser>();
        services.AddTransient<ArchidektParser>();
        services.AddDeckFlowDeckImporters();
        services.AddStudioCreatorTools(_dataDirectory);
        return services;
    }

    private static void AssertStore(object store, ICreatorSuppressionStore suppression, ICreatorIdentityResolver resolver)
    {
        Assert.Same(suppression, ReadField(store, "_suppressionStore"));
        var filter = Assert.IsAssignableFrom<ICreatorSuppressionFilter>(ReadField(store, "_suppressionFilter"));
        Assert.Same(resolver, Assert.IsType<Lazy<ICreatorIdentityResolver>>(ReadField(filter, "_resolver")).Value);
    }

    private static object? ReadField(object instance, string name)
        => instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(instance);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dataDirectory, recursive: true);
    }
}
