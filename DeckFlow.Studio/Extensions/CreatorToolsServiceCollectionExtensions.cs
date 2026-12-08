using System.Net.Http.Headers;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Knowledge.StatedRulesExtraction;
using DeckFlow.Core.Storage;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Extensions;

/// <summary>
/// DI registration extension for the creator-style engine.
/// </summary>
public static class CreatorToolsServiceCollectionExtensions
{
    /// <summary>Registers the Studio-local feature flag store and cache.</summary>
    public static IServiceCollection AddStudioFeatureFlags(this IServiceCollection services, string dataDirectory)
    {
        services.AddSingleton<IFeatureFlagStore>(_ => new FeatureFlagStore(Path.Combine(dataDirectory, "feedback.db")));
        services.AddSingleton<FeatureFlagCache>();
        services.AddSingleton<IFeatureFlagCache>(provider => provider.GetRequiredService<FeatureFlagCache>());
        services.AddHostedService(provider => provider.GetRequiredService<FeatureFlagCache>());
        return services;
    }

    /// <summary>
    /// Registers the service graph for Studio local creator tools.
    /// </summary>
    /// <param name="services">DI service collection.</param>
    /// <param name="dataDirectory">Directory containing local creator artifacts.</param>
    /// <param name="categoryKnowledgePath">Shared local category-knowledge.db path resolved by the host.</param>
    /// <returns>The same service collection, for chaining.</returns>
    /// <param name="contentKbDatabasePath">Local content knowledge database path.</param>
    public static IServiceCollection AddStudioCreatorTools(this IServiceCollection services, string dataDirectory, string categoryKnowledgePath, string contentKbDatabasePath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(dataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryKnowledgePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentKbDatabasePath);

        services.AddHttpClient("archidekt-owner", client =>
        {
            client.BaseAddress = new Uri("https://archidekt.com/");
            client.MaxResponseContentBufferSize = ArchidektOwnerClient.MaxResponseBytes;
            // Why: TryAddWithoutValidation keeps an unexpected version string from throwing FormatException; D-13 replaces the legacy agent.
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ArchidektUserAgent.Value);
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        });

        services.AddHttpClient("moxfield-owner", client =>
        {
            client.BaseAddress = new Uri(MoxfieldApiUrl.BaseUrl);
            client.MaxResponseContentBufferSize = MoxfieldOwnerClient.MaxResponseBytes;
            // Why: Moxfield's Cloudflare front rejects non-browser agents; match MoxfieldApiDeckImporter.
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", MoxfieldApiUrl.BrowserUserAgent);
            client.DefaultRequestHeaders.Referrer = new Uri(MoxfieldApiUrl.Referer);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", MoxfieldApiUrl.Accept);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", MoxfieldApiUrl.AcceptLanguage);
        });

        // Why: Studio creator tools share the local category knowledge database used by Web.
        services.AddSingleton(_ => new CategoryKnowledgeRepository(categoryKnowledgePath));
        services.AddSingleton<ICardNameGrounder, ScryfallCardNameGrounder>();
        services.AddSingleton<ICardGroundingGuard, CardGroundingGuard>();

        var creatorDeckCachePath = Path.Combine(dataDirectory, "creator-deck-cache.db");
        services.AddSingleton<ICreatorDeckCacheStore>(provider =>
            new CreatorDeckCacheStore(
                RelationalDatabaseConnection.FromSqlitePath(creatorDeckCachePath),
                suppressionStore: provider.GetRequiredService<ICreatorSuppressionStore>(),
                identityResolver: new Lazy<ICreatorIdentityResolver>(() => provider.GetRequiredService<ICreatorIdentityResolver>())));
        services.AddSingleton<ICreatorProfileSourceStore>(_ =>
            new CreatorProfileSourceStore(
                RelationalDatabaseConnection.FromSqlitePath(creatorDeckCachePath)));
        services.AddSingleton<ICreatorStyleProfileStore>(provider =>
            // Why: creator-style profiles live in Studio's local content-kb database.
            new CreatorStyleProfileStore(
                RelationalDatabaseConnection.FromSqlitePath(contentKbDatabasePath),
                suppressionStore: provider.GetRequiredService<ICreatorSuppressionStore>(),
                identityResolver: new Lazy<ICreatorIdentityResolver>(() => provider.GetRequiredService<ICreatorIdentityResolver>())));

        services.AddSingleton<ICreatorSuppressionGate, CreatorSuppressionGate>();
        services.AddSingleton<CreatorWhitelistPoolBuilder>();
        services.AddScoped<IArchidektOwnerClient, ArchidektOwnerClient>();
        services.AddSingleton<MoxfieldRequestPacer>();
        services.AddScoped<IMoxfieldOwnerClient, MoxfieldOwnerClient>();

        services.AddScoped<CreatorProfileDeckCrawler>();
        services.AddScoped<CreatorDeckCategoryResolver>();
        services.AddScoped<MeasuredStyleProfileBuilder>();
        services.AddScoped<ISubmittedDeckStatsBuilder, SubmittedDeckStatsBuilder>();
        services.AddScoped<ICreatorStylePacketService, CreatorStylePacketService>();

        return services;
    }
}
