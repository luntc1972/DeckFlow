using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Knowledge.StatedRulesExtraction;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Parsing;
using DeckFlow.Core.Storage;
using DeckFlow.Web.Extensions;
using DeckFlow.Studio.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Web.Services.Http;
using DeckFlow.Web.Services.Scryfall;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Net.Http;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

/// <summary>
/// Guards the creator-style DI graph required by Development ValidateOnBuild.
/// </summary>
// Why (WR-18): CreatorFlowDatabaseConnectionFactory reads three process-wide env vars
// (DECKFLOW_DATABASE_PROVIDER, DECKFLOW_DATABASE_CONNECTION_STRING, MTG_DATA_DIR) when resolving
// the stores below; this class was not previously in the serial collection, so xUnit could run it
// in parallel with a test that sets those variables (e.g. ProgramStartupTests) and either target
// Postgres unexpectedly or leak SQLite files outside its own temp CreatorStyleTestRoot.
[Collection("AdminEnvSerial")]
public sealed class CreatorStyleDiRegistrationTests
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private static readonly Type[] CreatorStyleRegistrationFloor =
    [
        typeof(CategoryKnowledgeRepository),
        typeof(ICardNameGrounder),
        typeof(ICardGroundingGuard),
        typeof(ICreatorDeckCacheStore),
        typeof(ICreatorCardTagCache),
        typeof(ICreatorProfileSourceStore),
        typeof(ICreatorStyleProfileStore),
        typeof(CreatorWhitelistPoolBuilder),
        typeof(IArchidektOwnerClient),
        typeof(IMoxfieldOwnerClient),
        typeof(MoxfieldRequestPacer),
        typeof(CreatorProfileDeckCrawler),
        typeof(CreatorDeckCategoryResolver),
        typeof(MeasuredStyleProfileBuilder),
        typeof(ISubmittedDeckStatsBuilder),
        typeof(ICreatorStylePacketService),
    ];

    private static readonly HashSet<Type> ScopedCreatorStyleServices =
    [
        typeof(DeckFlow.Studio.Services.CreatorProfileLinkService),
        typeof(IArchidektOwnerClient),
        typeof(IMoxfieldOwnerClient),
        typeof(CreatorProfileDeckCrawler),
        typeof(CreatorDeckCategoryResolver),
        typeof(MeasuredStyleProfileBuilder),
        typeof(ISubmittedDeckStatsBuilder),
        typeof(ICreatorStylePacketService),
    ];

    // Why (WR-14): ServiceCollection_ValidateOnBuild_ResolvesCreatorStyleScopedServicesWithinScope
    // used to hand-roll all fifteen registrations here instead of calling
    // AddStudioCreatorTools, so it validated a parallel copy of the DI graph - deleting a
    // registration from CreatorStyleServiceCollectionExtensions or changing a lifetime there
    // would not fail it. AddStudioCreatorTools_DescriptorDelta_ResolvesEveryCreatorStyleRegistration
    // below already resolves every descriptor the real extension adds (superset of the four
    // types the deleted test asserted), scoped ones from within a scope per
    // ScopedCreatorStyleServices, against the production AddStudioCreatorTools extension - so
    // it was deleted rather than kept as a redundant, driftable duplicate.

    [Fact]
    public void Resolve_RealArchidektOwnerClient_DoesNotThrow_WhenArchidektPipelineRegistered()
    {
        using var testRoot = CreatorStyleTestRoot.Create();
        using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
        using var dataDirScope = EnvScope.Set("MTG_DATA_DIR", Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"));
        var services = CreateCreatorStyleServiceCollection(testRoot.Environment);
        services.AddDeckFlowResiliencePipelines();
        services.AddStudioCreatorTools(Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "category-knowledge.db"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "content-kb.db"));

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });

        using IServiceScope scope = provider.CreateScope();
        // Why: a fake IArchidektOwnerClient cannot catch the missing-pipeline failure mode because ArchidektOwnerClient throws in its constructor.
        var ownerClient = scope.ServiceProvider.GetRequiredService<IArchidektOwnerClient>();
        Assert.IsType<ArchidektOwnerClient>(ownerClient);
        Assert.IsType<CreatorProfileDeckCrawler>(scope.ServiceProvider.GetRequiredService<CreatorProfileDeckCrawler>());
    }

    [Fact]
    public async Task ArchidektOwnerNamedClient_ArchidektHonestAgent_SendsUserAgentAndNoReferer()
    {
        using var testRoot = CreatorStyleTestRoot.Create();
        using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
        using var dataDirScope = EnvScope.Set("MTG_DATA_DIR", Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"));
        var handler = new HeaderCapturingHandler();
        var services = CreateCreatorStyleServiceCollection(testRoot.Environment);
        services.AddDeckFlowResiliencePipelines();
        services.AddStudioCreatorTools(Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "category-knowledge.db"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "content-kb.db"));
        services.AddHttpClient("archidekt-owner").ConfigurePrimaryHttpMessageHandler(() => handler);
        using ServiceProvider provider = services.BuildServiceProvider();

        ArchidektThrottle.ResetForTests();
        try
        {
            using IServiceScope scope = provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IArchidektOwnerClient>().ResolveUsernameAsync("snail");
        }
        finally
        {
            ArchidektThrottle.ResetForTests();
        }

        // Why: RestSharp may set its own agent per request, so the wire value must be asserted.
        Assert.Single(handler.Requests);
        Assert.Equal("https://archidekt.com/api/users/?username=snail", handler.Requests[0].RequestUri?.ToString());
        Assert.Equal(ArchidektUserAgent.Value, handler.Requests[0].UserAgent);
        Assert.False(handler.Requests[0].HasReferer);
    }

    [Fact]
    public void AddStudioCreatorTools_DescriptorDelta_ResolvesEveryCreatorStyleRegistration()
    {
        using var testRoot = CreatorStyleTestRoot.Create();
        using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
        using var dataDirScope = EnvScope.Set("MTG_DATA_DIR", Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"));
        var services = CreateCreatorStyleServiceCollection(testRoot.Environment);
        services.AddDeckFlowResiliencePipelines();

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(CategoryKnowledgeRepository));
        var baselineCount = services.Count;
        services.AddStudioCreatorTools(Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "category-knowledge.db"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "content-kb.db"));
        ServiceDescriptor[] addedDescriptors = [.. services.Skip(baselineCount)];

        Assert.Single(addedDescriptors, descriptor => descriptor.ServiceType == typeof(CategoryKnowledgeRepository));
        HashSet<Type> addedServiceTypes = [.. addedDescriptors.Select(descriptor => descriptor.ServiceType)];
        var missingFloor = CreatorStyleRegistrationFloor
            .Where(serviceType => !addedServiceTypes.Contains(serviceType))
            .Select(serviceType => serviceType.Name)
            .ToArray();
        Assert.True(
            missingFloor.Length == 0,
            "Creator-style descriptor delta is missing floor registrations: " + string.Join(", ", missingFloor));

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
        using IServiceScope scope = provider.CreateScope();
        Assert.NotNull(provider.GetRequiredService<CategoryKnowledgeRepository>());
        Assert.Same(
            provider.GetRequiredService<ICreatorDeckCacheStore>(),
            scope.ServiceProvider.GetRequiredService<ICreatorCardTagCache>());

        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(addedDescriptors,
            descriptor => descriptor.ServiceType == typeof(DeckFlow.Studio.Services.CreatorProfileLinkService)).Lifetime);

        foreach (ServiceDescriptor descriptor in addedDescriptors)
        {
            if (descriptor.ServiceType.IsGenericTypeDefinition || IsHttpClientFactoryPlumbing(descriptor.ServiceType))
            {
                continue;
            }

            IServiceProvider resolver = ScopedCreatorStyleServices.Contains(descriptor.ServiceType)
                ? scope.ServiceProvider
                : provider;
            object? resolved = resolver.GetRequiredService(descriptor.ServiceType);
            Assert.NotNull(resolved);
        }
    }

    [Fact]
    public void Resolve_RealMoxfieldOwnerClient_DoesNotThrow_WhenMoxfieldPipelineRegistered()
    {
        using var testRoot = CreatorStyleTestRoot.Create();
        using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
        using var dataDirScope = EnvScope.Set("MTG_DATA_DIR", Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"));
        var services = CreateCreatorStyleServiceCollection(testRoot.Environment);
        services.AddDeckFlowResiliencePipelines();
        services.AddStudioCreatorTools(Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "category-knowledge.db"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "content-kb.db"));
        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using IServiceScope scope = provider.CreateScope();
        Assert.IsType<MoxfieldOwnerClient>(scope.ServiceProvider.GetRequiredService<IMoxfieldOwnerClient>());
        Assert.IsType<CreatorProfileDeckCrawler>(scope.ServiceProvider.GetRequiredService<CreatorProfileDeckCrawler>());
    }

    [Fact]
    public async Task MoxfieldOwnerNamedClient_SendsBrowserHeadersToMoxfieldApi()
    {
        using var testRoot = CreatorStyleTestRoot.Create();
        using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
        using var dataDirScope = EnvScope.Set("MTG_DATA_DIR", Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"));
        var handler = new HeaderCapturingHandler();
        var services = CreateCreatorStyleServiceCollection(testRoot.Environment);
        services.AddDeckFlowResiliencePipelines();
        services.AddStudioCreatorTools(Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "category-knowledge.db"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "content-kb.db"));
        services.AddHttpClient("moxfield-owner").ConfigurePrimaryHttpMessageHandler(() => handler);
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        _ = await scope.ServiceProvider.GetRequiredService<IMoxfieldOwnerClient>().ListDeckSummariesAsync("snail");
        Assert.Single(handler.Requests);
        Assert.Equal("https://api2.moxfield.com/v2/decks/search?authorUserNames=snail&pageNumber=1&pageSize=50", handler.Requests[0].RequestUri?.ToString());
        const string expectedUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/135.0.0.0 Safari/537.36";
        Assert.Equal(expectedUserAgent, typeof(MoxfieldApiUrl).GetField(nameof(MoxfieldApiUrl.BrowserUserAgent))?.GetRawConstantValue());
        Assert.Equal(expectedUserAgent, handler.Requests[0].UserAgent);
        Assert.True(handler.Requests[0].HasReferer);
    }

    [Fact]
    public void AddStudioCreatorTools_MoxfieldRequestPacer_IsOneSingletonAcrossScopes()
    {
        using var testRoot = CreatorStyleTestRoot.Create();
        using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING");
        using var dataDirScope = EnvScope.Set("MTG_DATA_DIR", Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"));
        var services = CreateCreatorStyleServiceCollection(testRoot.Environment);
        services.AddDeckFlowResiliencePipelines();
        services.AddStudioCreatorTools(Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "category-knowledge.db"), Path.Combine(testRoot.Environment.ContentRootPath, "..", "artifacts", "content-kb.db"));
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(MoxfieldRequestPacer));
        Assert.Equal(ServiceLifetime.Singleton, services.Single(descriptor => descriptor.ServiceType == typeof(MoxfieldRequestPacer)).Lifetime);
        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using IServiceScope first = provider.CreateScope();
        using IServiceScope second = provider.CreateScope();
        Assert.Same(first.ServiceProvider.GetRequiredService<MoxfieldRequestPacer>(), second.ServiceProvider.GetRequiredService<MoxfieldRequestPacer>());
    }

    private static ServiceCollection CreateCreatorStyleServiceCollection(IWebHostEnvironment environment)
    {
        var services = new ServiceCollection();

        services.AddSingleton<IWebHostEnvironment>(environment);
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddMemoryCache();
        services.AddOptions();
        services.AddStudioContentKbStores(Path.Combine(environment.ContentRootPath, "..", "artifacts", "content-kb.db"));
        services.AddTransient<MoxfieldParser>();
        services.AddTransient<ArchidektParser>();
        services.AddDeckFlowDeckImporters();

        services.AddDeckFlowHttpClients();
        services.AddDeckFlowScryfallServices();
        services.AddStudioFeatureFlags();


        return services;
    }

    private static bool IsHttpClientFactoryPlumbing(Type serviceType)
    {
        if (serviceType == typeof(IHttpClientFactory)
            || serviceType == typeof(IHttpMessageHandlerFactory))
        {
            return true;
        }

        if (!serviceType.IsGenericType)
        {
            return false;
        }

        Type genericTypeDefinition = serviceType.GetGenericTypeDefinition();
        Type[] genericArguments = serviceType.GetGenericArguments();
        return genericArguments.Length == 1
            && genericArguments[0] == typeof(Microsoft.Extensions.Http.HttpClientFactoryOptions)
            && (genericTypeDefinition == typeof(Microsoft.Extensions.Options.IConfigureOptions<>)
                || genericTypeDefinition == typeof(Microsoft.Extensions.Options.IOptionsChangeTokenSource<>));
    }

    private sealed class CreatorStyleTestRoot(string parentDirectory, FakeWebHostEnvironment environment) : IDisposable
    {
        public FakeWebHostEnvironment Environment { get; } = environment;

        public static CreatorStyleTestRoot Create()
        {
            var parentDirectory = Path.Combine(Path.GetTempPath(), "deckflow-creator-style-di", Guid.NewGuid().ToString("N"));
            var contentRootPath = Path.Combine(parentDirectory, "app");

            Directory.CreateDirectory(Path.Combine(contentRootPath, "content-kb", "seed"));
            Directory.CreateDirectory(Path.Combine(parentDirectory, "artifacts"));

            return new CreatorStyleTestRoot(parentDirectory, new FakeWebHostEnvironment(contentRootPath));
        }

        public void Dispose()
        {
            if (Directory.Exists(parentDirectory))
            {
                foreach (var pattern in new[] { "*.db", "*.sqlite" })
                {
                    foreach (var path in Directory.EnumerateFiles(parentDirectory, pattern, SearchOption.AllDirectories))
                    {
                        ClearPool(path);
                    }
                }
                Directory.Delete(parentDirectory, recursive: true);
            }
        }
    }

    private sealed class FakeWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "DeckFlow.Studio.Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = Environments.Development;
        public string WebRootPath { get; set; } = contentRootPath;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class HeaderCapturingHandler : HttpMessageHandler
    {
        public List<(Uri? RequestUri, string UserAgent, bool HasReferer)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.TryGetValues("User-Agent", out var values);
            Requests.Add((request.RequestUri, string.Join(" ", values ?? []), request.Headers.Referrer is not null));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "totalPages": 1, "data": [] }""", System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

}
