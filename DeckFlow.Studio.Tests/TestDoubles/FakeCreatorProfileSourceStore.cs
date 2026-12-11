using DeckFlow.Core.Content;

namespace DeckFlow.Studio.Tests;

/// <summary>
/// In-memory stand-in for <see cref="ICreatorProfileSourceStore"/> that records reads and upserts
/// and supports configured read failures for tests.
/// </summary>
internal sealed class FakeCreatorProfileSourceStore(CreatorProfileSource? existing = null) : ICreatorProfileSourceStore
{
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    private readonly CreatorProfileSource? _existing = existing;

    public List<CreatorProfileSource> Upserts { get; } = [];
    public Dictionary<string, CreatorProfileSource> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Reads { get; } = [];
    public Exception? ReadException { get; set; }

    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<CreatorProfileSource?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        Reads.Add(slug);
        return ReadException is null
            ? Task.FromResult(Sources.GetValueOrDefault(slug) ?? _existing)
            : Task.FromException<CreatorProfileSource?>(ReadException);
    }

    public Task SetLastCrawledAsync(string slug, DateTimeOffset whenUtc, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task UpsertAsync(CreatorProfileSource source, CancellationToken cancellationToken = default)
    {
        Upserts.Add(source);
        Sources[source.Slug] = source;
        return Task.CompletedTask;
    }
}
