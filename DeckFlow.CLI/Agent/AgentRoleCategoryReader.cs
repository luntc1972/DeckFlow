using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentRoleCategoryReader(
    ICategoryKnowledgeReader? local,
    Func<CancellationToken, Task<ICategoryKnowledgeReader?>> remote,
    IReadOnlySet<string> deckNames,
    TimeProvider clock) : ICategoryKnowledgeReader
{
    private const int BatchSize = 250;
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(10);

    private async Task<T> ForwardAsync<T>(Func<ICategoryKnowledgeReader, Task<T>> read, CancellationToken cancellationToken)
    {
        var first = local ?? await remote(cancellationToken).ConfigureAwait(false)
            ?? throw Unavailable(CategoryKnowledgeUnavailableReason.Unreachable);
        return await read(first).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default) =>
        LookupAsync(cardNames, null, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default) =>
        LookupAsync(cardNames, options, cancellationToken);

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> LookupAsync(
        IReadOnlyCollection<string> cardNames, CategoryLookupOptions? options, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(LookupTimeout, clock);
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var token = lookup.Token;
        var names = cardNames.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var remoteNames = names.Where(deckNames.Contains).ToArray();
        var reason = CategoryKnowledgeUnavailableReason.Unreachable;

        foreach (var useRemote in new[] { false, true })
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                break;
            }

            if (useRemote && remoteNames.Length == 0)
            {
                continue;
            }

            try
            {
                var source = useRemote ? await remote(token).ConfigureAwait(false) : local;
                if (source is null)
                {
                    continue;
                }

                var result = names.ToDictionary(name => name, _ => (IReadOnlyList<string>)Array.Empty<string>(),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var batch in (useRemote ? remoteNames : names).Chunk(BatchSize))
                {
                    token.ThrowIfCancellationRequested();
                    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> ReadBatchAsync() => options is null
                        ? source.GetCategoriesForNamesAsync(batch, token)
                        : source.GetCategoriesForNamesAsync(batch, options, token);

                    // SQLite can execute its async methods synchronously, including waiting on a locked file.
                    var read = useRemote ? ReadBatchAsync() : Task.Run(ReadBatchAsync, token);
                    var categories = await read.WaitAsync(token).ConfigureAwait(false);
                    if (categories is null || categories.Values.Any(list => list is null || list.Any(category => category is null)))
                    {
                        throw Unavailable(CategoryKnowledgeUnavailableReason.BadResponse);
                    }

                    foreach (var name in batch)
                    {
                        if (categories.TryGetValue(name, out var list))
                        {
                            result[name] = list;
                        }
                    }
                }

                token.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The builder logs the exception. Keep all source text, including inner exceptions, out of it.
                reason = ex is CategoryKnowledgeUnavailableException unavailable
                    ? unavailable.Reason
                    : CategoryKnowledgeUnavailableReason.BadResponse;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        throw Unavailable(deadline.IsCancellationRequested ? CategoryKnowledgeUnavailableReason.Timeout : reason);
    }

    private static CategoryKnowledgeUnavailableException Unavailable(CategoryKnowledgeUnavailableReason reason) =>
        new(reason, "Category data was unavailable for initial role assignment.");

    /// <inheritdoc />
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null,
        CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCategoryRowsAsync(cardName, boardFilter, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName,
        CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCategoryRowsForCommanderAsync(commanderName, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows,
        CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCategoryRowsForCommanderAsync(commanderName, maxRows, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName,
        CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCategoryDeckCountsForCommanderAsync(commanderName, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<CommanderCategoryKnowledge> GetCommanderCategoryKnowledgeAsync(string commanderName,
        CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCommanderCategoryKnowledgeAsync(commanderName, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetProcessedDeckCountAsync(cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCommanderDeckCountAsync(commanderName, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCategoriesAsync(cardName, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCategoryDeckCountsAsync(cardName, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetBoardRolesForNamesAsync(cardNames, board, options, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null,
        CancellationToken cancellationToken = default) =>
        ForwardAsync(source => source.GetCardDeckTotalsAsync(cardName, boardFilter, cancellationToken), cancellationToken);
}
