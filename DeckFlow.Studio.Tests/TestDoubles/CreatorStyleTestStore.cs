using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Studio.Tests;

internal sealed class CreatorStyleTestStore(params string[] slugs) : ICreatorStyleProfileStore
{
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UpsertAsync(CreatorStyleProfile profile, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<CreatorStyleProfile?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult<CreatorStyleProfile?>(null);
    public Func<CancellationToken, Task<IReadOnlyList<CreatorStyleProfileSummary>>>? Load { get; init; }

    public Task<IReadOnlyList<CreatorStyleProfileSummary>> GetAllAsync(CancellationToken cancellationToken = default)
        => Load?.Invoke(cancellationToken) ?? Task.FromResult<IReadOnlyList<CreatorStyleProfileSummary>>(slugs.Select(slug => new CreatorStyleProfileSummary
        {
            Slug = slug,
            Platform = "youtube",
            MinDecks = 5,
            UpdatedUtc = DateTimeOffset.UnixEpoch,
        }).ToArray());
}
