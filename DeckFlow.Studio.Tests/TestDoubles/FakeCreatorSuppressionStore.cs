using DeckFlow.Core.Content;

namespace DeckFlow.Studio.Tests;

internal sealed class FakeCreatorSuppressionStore : ICreatorSuppressionStore
{
    public ISet<string> Suppressed { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public int ListCalls { get; private set; }
    public int ListCallCount => ListCalls;
    public List<CreatorSuppression> Rows { get; } = [];
    public Exception? ReadException { get; set; }
    public long Revision { get; set; }

    public Task SuppressAsync(string slug, IReadOnlyList<string> aliases, string reason, DateTimeOffset requestedUtc, string? note, CancellationToken cancellationToken = default)
    {
        Rows.RemoveAll(row => CreatorSuppressionMatcher.ValueComparer.Equals(row.Slug, slug));
        Rows.Add(new CreatorSuppression { Slug = slug, Aliases = aliases, Reason = reason, RequestedUtc = requestedUtc, Note = note });
        return Task.CompletedTask;
    }
    public Task UnsuppressAsync(string slug, CancellationToken cancellationToken = default)
    {
        Rows.RemoveAll(row => CreatorSuppressionMatcher.ValueComparer.Equals(row.Slug, slug));
        Suppressed.Remove(slug);
        return Task.CompletedTask;
    }
    public Task SetAliasesAsync(string slug, IReadOnlyList<string> aliases, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<long> GetRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult(Revision);
    public Task<long?> GetSyncedRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    public Task<CreatorSuppressionSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ApplySnapshotAsync(CreatorSuppressionSnapshot snapshot, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> IsStaleComparedToAsync(ICreatorSuppressionStore productionStore, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task<IReadOnlyList<CreatorSuppression>> ListAsync(CancellationToken cancellationToken = default)
    {
        ListCalls++;
        if (ReadException is not null)
        {
            throw ReadException;
        }
        return Task.FromResult<IReadOnlyList<CreatorSuppression>>(Rows.Concat(Suppressed.Select(slug => new CreatorSuppression
        {
            Slug = slug,
            Aliases = Array.Empty<string>(),
            Reason = "test",
            RequestedUtc = DateTimeOffset.UtcNow,
        })).ToList());
    }
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

internal sealed class ThrowingCreatorSuppressionStore : ICreatorSuppressionStore
{
    private static readonly InvalidOperationException ReadFailure = new("Suppression store unavailable.");

    public Task SuppressAsync(string slug, IReadOnlyList<string> aliases, string reason, DateTimeOffset requestedUtc, string? note, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UnsuppressAsync(string slug, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SetAliasesAsync(string slug, IReadOnlyList<string> aliases, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<long> GetRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult(0L);
    public Task<long?> GetSyncedRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);
    public Task<CreatorSuppressionSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) => throw ReadFailure;
    public Task ApplySnapshotAsync(CreatorSuppressionSnapshot snapshot, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> IsStaleComparedToAsync(ICreatorSuppressionStore productionStore, CancellationToken cancellationToken = default) => throw ReadFailure;
    public Task<IReadOnlyList<CreatorSuppression>> ListAsync(CancellationToken cancellationToken = default) => throw ReadFailure;
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

internal sealed class FakeCreatorIdentityResolver : ICreatorIdentityResolver
{
    public Dictionary<string, CreatorIdentity> Identities { get; } = new(CreatorSuppressionMatcher.ValueComparer);
    public string? ThrowOn { get; set; }
    public Exception? ExceptionToThrow { get; set; }
    public int ResolveAsyncCalls { get; private set; }
    public int ResolveManyAsyncCalls { get; private set; }

    public Task<CreatorIdentity?> ResolveAsync(string anyRepresentation, CancellationToken cancellationToken = default)
    {
        ResolveAsyncCalls++;
        if (string.Equals(anyRepresentation, ThrowOn, StringComparison.OrdinalIgnoreCase))
        {
            throw ExceptionToThrow ?? new CreatorAliasConflictException(anyRepresentation, "first, second");
        }
        return Task.FromResult(Identities.GetValueOrDefault(anyRepresentation));
    }

    public Task<IReadOnlyDictionary<string, CreatorIdentity?>> ResolveManyAsync(IReadOnlyCollection<string> representations, CancellationToken cancellationToken = default)
    {
        ResolveManyAsyncCalls++;
        foreach (var representation in representations)
        {
            if (string.Equals(representation, ThrowOn, StringComparison.OrdinalIgnoreCase))
            {
                throw ExceptionToThrow ?? new CreatorAliasConflictException(representation, "first, second");
            }
        }
        return Task.FromResult<IReadOnlyDictionary<string, CreatorIdentity?>>(representations.ToDictionary(representation => representation, representation => (CreatorIdentity?)Identities.GetValueOrDefault(representation), CreatorSuppressionMatcher.ValueComparer));
    }
}
