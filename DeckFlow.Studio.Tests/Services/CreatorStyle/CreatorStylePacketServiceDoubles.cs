using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Models;
using DeckFlow.Studio.Services.CreatorStyle;

namespace DeckFlow.Studio.Tests;

internal sealed class CountingCreatorStyleProfileStore : ICreatorStyleProfileStore
{
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public int ReadCount { get; private set; }
    public Task<IReadOnlyList<CreatorStyleProfileSummary>> GetAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<CreatorStyleProfileSummary>>(Array.Empty<CreatorStyleProfileSummary>());
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UpsertAsync(CreatorStyleProfile profile, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<CreatorStyleProfile?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        ReadCount++;
        return Task.FromResult<CreatorStyleProfile?>(null);
    }
}

internal sealed class ThrowingCreatorDeckCacheStore : ICreatorDeckCacheStore
{
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> DeleteExceptAsync(string creatorSlug, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task UpsertAsync(CreatorDeckCacheEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlyDictionary<string, int>> CountByCreatorAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<CreatorDeckCacheEntry>> GetByCreatorAsync(string creatorSlug, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<string?> GetContentHashAsync(string creatorSlug, string deckId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<CreatorDeckMembership>> GetMembershipsAsync(string creatorSlug, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ClaimLegacyRowsAsync(string creatorSlug, string primaryPlatform, string primaryUsername, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<bool> UpsertForAccountAsync(CreatorDeckCacheEntry entry, string accountUsername, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task AttributeAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> deckIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<int> PruneAccountAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class ThrowingSubmittedDeckStatsBuilder : ISubmittedDeckStatsBuilder
{
    public Task<SubmittedDeckAnalysis> BuildAsync(string deckSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class ThrowingCardGroundingGuard : ICardGroundingGuard
{
    public Task<CardGroundingVerdict> TryValidateAsync(string candidateName, CardGroundingDeckContext deckContext, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<CardGroundingBatchResult> ValidateAllAsync(IReadOnlyList<string> candidateNames, CardGroundingDeckContext deckContext, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
