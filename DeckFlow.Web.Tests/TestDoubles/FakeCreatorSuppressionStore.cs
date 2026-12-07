using DeckFlow.Core.Content;

namespace DeckFlow.Web.Tests;

internal sealed class FakeCreatorSuppressionStore : ICreatorSuppressionStore
{
    public ISet<string> Suppressed { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public List<CreatorSuppression> Rows { get; } = [];

    public Exception? ReadException { get; set; }

    public long Revision { get; set; }

    public Task SuppressAsync(string slug, IReadOnlyList<string> aliases, string reason, DateTimeOffset requestedUtc, string? note, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UnsuppressAsync(string slug, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<long> GetRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult(Revision);
    public int ListCallCount { get; private set; }

    public Task<IReadOnlyList<CreatorSuppression>> ListAsync(CancellationToken cancellationToken = default)
    {
        ListCallCount++;
        if (ReadException is not null)
        {
            throw ReadException;
        }

        // Why: identity-aware callers read ListAsync, so Suppressed must be visible here.
        return Task.FromResult<IReadOnlyList<CreatorSuppression>>(
            [.. Rows, .. Suppressed.Select(slug => new CreatorSuppression { Slug = slug, Aliases = [], Reason = "test", RequestedUtc = DateTimeOffset.UnixEpoch })]);
    }
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
