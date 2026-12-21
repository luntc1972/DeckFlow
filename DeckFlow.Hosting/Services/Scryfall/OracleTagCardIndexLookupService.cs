using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services.FeatureFlags;

namespace DeckFlow.Web.Services.Scryfall;

/// <summary>Looks up card tags in the bundled Scryfall oracle-tag index.</summary>
public sealed class OracleTagCardIndexLookupService(OracleTagCardIndexProvider provider, IFeatureFlagCache flagCache)
    : IScryfallTaggerLookupService
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> LookupOracleTagsAsync(string cardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);

        if (!flagCache.IsEnabled("service.scryfall-tagger.enabled"))
            return Task.FromResult<IReadOnlyList<string>>([]);

        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(provider.Index?.Lookup(cardName) ?? []);
    }
}
