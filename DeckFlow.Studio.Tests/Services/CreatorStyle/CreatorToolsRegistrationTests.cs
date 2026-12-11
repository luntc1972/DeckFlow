using System.Reflection;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Parsing;
using DeckFlow.Core.Storage;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Web.Tests.Infrastructure;
using DeckFlow.Studio.ViewModels;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

[Collection("AdminEnvSerial")]
public sealed class CreatorToolsRegistrationTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    public CreatorToolsRegistrationTests() => Directory.CreateDirectory(_dataDirectory);

    [Fact]
    public async Task AddStudioCreatorTools_ResolvesPacketServiceCrawlerAndProfileBuilder()
    {
        using var env = EnvScope.Clear("MTG_DATA_DIR");
        await using var app = CreateBuilder().Build();
        var provider = app.Services;
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        Assert.NotNull(services.GetRequiredService<ICreatorStylePacketService>());
        Assert.NotNull(services.GetRequiredService<CreatorProfileDeckCrawler>());
        Assert.NotNull(services.GetRequiredService<CreatorProfileLinkService>());
        Assert.NotNull(services.GetRequiredService<MeasuredStyleProfileBuilder>());
        Assert.NotNull(services.GetRequiredService<IDeckEntryLoader>());
        Assert.NotNull(services.GetRequiredService<IMoxfieldDeckImporter>());
        Assert.NotNull(services.GetRequiredService<IArchidektDeckImporter>());
    }

    [Fact]
    public async Task AddStudioCreatorTools_ReusesStudioSuppressionRegistrations()
    {
        using var env = EnvScope.Clear("MTG_DATA_DIR");
        var builder = CreateBuilder();
        var services = builder.Services;
        foreach (var type in new[] { typeof(ICreatorSuppressionStore), typeof(ICreatorIdentityResolver), typeof(IContentSourceStore), typeof(IContentSiteIndexStore) })
            Assert.Single(services, service => service.ServiceType == type);

        await using var app = builder.Build();
        var provider = app.Services;
        var suppression = provider.GetRequiredService<ICreatorSuppressionStore>();
        var resolver = provider.GetRequiredService<ICreatorIdentityResolver>();
        await suppression.SuppressAsync("test-slug", [], "test", DateTimeOffset.UtcNow, null);
        var fresh = new CreatorSuppressionStore(RelationalDatabaseConnection.FromSqlitePath(Path.Combine(_dataDirectory, "content-kb.db")));
        Assert.Contains(await fresh.ListAsync(), row => row.Slug == "test-slug");
        AssertStore(provider.GetRequiredService<ICreatorDeckCacheStore>(), suppression, resolver);
        AssertStore(provider.GetRequiredService<ICreatorStyleProfileStore>(), suppression, resolver);
    }

    [Fact]
    public async Task CreatorStores_IgnorePostgresProvider_UseLocalSqlite()
    {
        var prior = Environment.GetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER");
        try
        {
            Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER", "Postgres");
            using var env = EnvScope.Clear("MTG_DATA_DIR");
            await using var app = CreateBuilder().Build();
            var provider = app.Services;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfigureServices_CategoryKnowledgeRepository_UsesWebPath(bool configured)
    {
        var dataRoot = Path.Combine(_dataDirectory, "configured");
        using var env = configured ? EnvScope.Set("MTG_DATA_DIR", dataRoot) : EnvScope.Clear("MTG_DATA_DIR");
        var builder = CreateBuilder();
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;
        Assert.Equal(Path.Combine(configured ? dataRoot : Path.Combine(_dataDirectory, "artifacts"), "category-knowledge.db"),
            services.GetRequiredService<CategoryKnowledgeRepository>().DatabasePath);
        Assert.NotNull(services.GetRequiredService<ICreatorStylePacketService>());
        Assert.NotNull(services.GetRequiredService<CreatorStyleCoordinator>());
        Assert.NotNull(services.GetRequiredService<CreatorProfileCoordinator>());
        Assert.NotNull(services.GetRequiredService<YoutubeExportCoordinator>());
        Assert.NotNull(services.GetRequiredService<CreatorProfileDeckCrawler>());
        Assert.NotNull(services.GetRequiredService<CreatorProfileLinkService>());
        Assert.NotNull(services.GetRequiredService<MeasuredStyleProfileBuilder>());
    }

    [Fact]
    public async Task ConfigureServices_FeatureFlags_UsesOnlyStudioDefaults()
    {
        using var env = EnvScope.Clear("MTG_DATA_DIR");
        var builder = CreateBuilder();
        var registrations = builder.Services;
        Assert.Single(registrations, descriptor => descriptor.ServiceType == typeof(IFeatureFlagCache));
        Assert.DoesNotContain(registrations, descriptor =>
            descriptor.ServiceType == typeof(IFeatureFlagStore) || descriptor.ServiceType == typeof(FeatureFlagStore) ||
            descriptor.ImplementationType == typeof(FeatureFlagStore));

        await using var app = builder.Build();
        Assert.IsType<StudioFeatureFlagCache>(app.Services.GetRequiredService<IFeatureFlagCache>());
        Assert.DoesNotContain(registrations.Where(descriptor => descriptor.ServiceType == typeof(IHostedService)), descriptor =>
            descriptor.ImplementationType == typeof(FeatureFlagCache) ||
            descriptor.ImplementationInstance is FeatureFlagCache ||
            descriptor.ImplementationFactory?.Invoke(app.Services) is FeatureFlagCache);
    }

    private WebApplicationBuilder CreateBuilder()
    {
        var contentRoot = Path.Combine(_dataDirectory, "DeckFlow.Studio");
        Directory.CreateDirectory(contentRoot);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = contentRoot,
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });
        builder.Host.UseDefaultServiceProvider(options =>
        {
            options.ValidateOnBuild = true;
            options.ValidateScopes = true;
        });
        Program.ConfigureServices(builder, _dataDirectory);
        return builder;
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
