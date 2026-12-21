using System.Collections.Concurrent;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

/// <summary>Shares each Wizards rules request across all mechanic lookups in one observation host.</summary>
internal sealed class AgentObservationMechanicLookup : IMechanicLookupService
{
    private readonly WotcMechanicLookupService _lookup;

    /// <summary>Creates a lookup with downloads scoped to the observation host.</summary>
    public AgentObservationMechanicLookup(IMemoryCache cache, IHttpClientFactory factory)
    {
        var downloads = new ConcurrentDictionary<string, Lazy<Task<string>>>(StringComparer.Ordinal);
        _lookup = new WotcMechanicLookupService(cache, (url, cancellationToken) => downloads.GetOrAdd(url,
            key => new Lazy<Task<string>>(() => DownloadAsync(key, cancellationToken))).Value);

        async Task<string> DownloadAsync(string url, CancellationToken cancellationToken)
        {
            using var client = factory.CreateClient(AgentObservationSession.WizardsRulesClient);
            var rules = await client.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(rules) ? throw new HttpRequestException("Wizards rules content was empty.") : rules;
        }
    }

    /// <inheritdoc />
    public Task<MechanicLookupResult> LookupAsync(string mechanicName, CancellationToken cancellationToken = default) =>
        _lookup.LookupAsync(mechanicName, cancellationToken);
}
