using DeckFlow.Core.Content;

namespace DeckFlow.Studio.Tests;

internal sealed class ProfileLinkSourceStore : ICreatorProfileSourceStore
{
    public Dictionary<string, CreatorProfileSource> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Reads { get; } = [];
    public Exception? ReadException { get; set; }

    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task SetLastCrawledAsync(string slug, DateTimeOffset whenUtc, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UpsertAsync(CreatorProfileSource source, CancellationToken cancellationToken = default)
    {
        Sources[source.Slug] = source;
        return Task.CompletedTask;
    }

    public Task<CreatorProfileSource?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        Reads.Add(slug);
        return ReadException is null
            ? Task.FromResult(Sources.GetValueOrDefault(slug))
            : Task.FromException<CreatorProfileSource?>(ReadException);
    }
}
