using System.Net.Http;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Polly.Registry;

namespace DeckFlow.Web.Services;

/// <summary>
/// Composes the Core Commander Spellbook service from Web infrastructure (HTTP client factory,
/// resilience pipelines and the shared memory cache).
/// </summary>
internal static class CommanderSpellbookComposition
{
    /// <summary>Logger category the service used before it moved to Core.</summary>
    internal const string LoggerCategory = "DeckFlow.Web.Services.CommanderSpellbookService";

    /// <summary>Creates the Core service, resolving the <c>spellbook</c> pipeline eagerly as before.</summary>
    /// <param name="httpClientFactory">Supplies the named Spellbook client on each POST.</param>
    /// <param name="pipelineProvider">Provides the <c>spellbook</c> resilience pipeline.</param>
    /// <param name="memoryCache">The shared cache, adapted to the Core cache contract.</param>
    /// <param name="canonicalCardNameResolver">Resolves canonical card names.</param>
    /// <param name="logger">Optional logger; a null logger is a no-op inside the service.</param>
    /// <param name="postJsonAsync">Optional POST override, used even when a transport exists.</param>
    /// <param name="includeAgentDetail">Whether combo detail is requested for agent use.</param>
    /// <param name="proofTargets">Sealed package entry names, or null to use the standard lookup.</param>
    internal static CommanderSpellbookService Create(
        IHttpClientFactory httpClientFactory,
        ResiliencePipelineProvider<string> pipelineProvider,
        IMemoryCache memoryCache,
        ICanonicalCardNameResolver canonicalCardNameResolver,
        ILogger? logger = null,
        Func<string, CancellationToken, Task<string?>>? postJsonAsync = null,
        bool includeAgentDetail = false,
        IReadOnlyList<IReadOnlyList<string>>? proofTargets = null)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        ArgumentNullException.ThrowIfNull(memoryCache);
        ArgumentNullException.ThrowIfNull(canonicalCardNameResolver);
        // Why: the transport resolves the "spellbook" pipeline eagerly, as the service constructor did before.
        var transport = new CommanderSpellbookTransport(
            () => httpClientFactory.CreateClient(CommanderSpellbookTransport.HttpClientName),
            pipelineProvider);
        return new CommanderSpellbookService(
            new MemoryCacheAdapter(memoryCache),
            canonicalCardNameResolver,
            postJsonAsync ?? transport.PostJsonAsync,
            logger,
            includeAgentDetail,
            proofTargets,
            postJsonAsync is null ? transport.PostPageJsonAsync : null);
    }

    private sealed class MemoryCacheAdapter(IMemoryCache memoryCache) : ICommanderSpellbookCache
    {
        public bool TryGetValue<T>(string key, out T? value) => memoryCache.TryGetValue(key, out value);

        public void Set<T>(string key, T value, TimeSpan expiration) => memoryCache.Set(key, value, expiration);
    }
}
