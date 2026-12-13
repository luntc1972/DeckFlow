using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Services;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Hand-written <see cref="ICategoryKnowledgeReader"/> that returns canned data and records which overloads ran.
/// </summary>
internal sealed class FakeCategoryKnowledgeReader : ICategoryKnowledgeReader
{
    private int _commanderQueriesEntered;

    public IReadOnlyList<CategoryKnowledgeRow> CommanderRows { get; set; } = Array.Empty<CategoryKnowledgeRow>();

    public IReadOnlyDictionary<string, int> CommanderCategoryDeckCounts { get; set; } = new Dictionary<string, int>();

    public int CommanderDeckCount { get; set; }

    public int ProcessedDeckCount { get; set; }

    public CardDeckTotals CardTotals { get; set; } = new(0, new Dictionary<string, int>());

    /// <summary>When set, commander queries wait on this task before returning.</summary>
    public Task? CommanderQueryBlocker { get; set; }

    /// <summary>When set, commander queries throw this after entering.</summary>
    public Exception? CommanderQueryException { get; set; }

    public int CommanderQueriesEntered => Volatile.Read(ref _commanderQueriesEntered);

    public int? LastMaxRows { get; private set; }

    public string? LastBoardFilter { get; private set; }

    public string? NamesOverloadUsed { get; private set; }

    public CategoryLookupOptions? LastLookupOptions { get; private set; }

    public int NamesLookupCalls { get; private set; }

    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<CategoryKnowledgeRow>>(Array.Empty<CategoryKnowledgeRow>());

    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
        => Task.FromResult(CommanderRows);

    public async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default)
    {
        LastMaxRows = maxRows;
        await EnterCommanderQueryAsync();
        return CommanderRows;
    }

    public async Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        await EnterCommanderQueryAsync();
        return CommanderCategoryDeckCounts;
    }

    public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(ProcessedDeckCount);

    public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default)
        => Task.FromResult(CommanderDeckCount);

    public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyDictionary<string, int>>(new Dictionary<string, int>());

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default)
    {
        NamesLookupCalls++;
        NamesOverloadUsed = "plain";
        return Task.FromResult(EmptyLookup(cardNames));
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default)
    {
        NamesLookupCalls++;
        NamesOverloadUsed = "options";
        LastLookupOptions = options;
        return Task.FromResult(EmptyLookup(cardNames));
    }

    /// <summary>Roles returned for matching card names in board lookups.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>> BoardRoles { get; set; }
        = new Dictionary<string, IReadOnlyList<BoardCategoryRole>>(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        LastBoardFilter = board;
        LastLookupOptions = options;
        var roles = cardNames.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(
            name => name, name => BoardRoles.GetValueOrDefault(name) ?? [], StringComparer.OrdinalIgnoreCase);
        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>>(roles);
    }

    public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
    {
        LastBoardFilter = boardFilter;
        return Task.FromResult(CardTotals);
    }

    private async Task EnterCommanderQueryAsync()
    {
        Interlocked.Increment(ref _commanderQueriesEntered);
        if (CommanderQueryBlocker is not null)
        {
            await CommanderQueryBlocker;
        }

        if (CommanderQueryException is not null)
        {
            throw CommanderQueryException;
        }
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyLookup(IReadOnlyCollection<string> cardNames)
        => cardNames
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(name => name, _ => (IReadOnlyList<string>)Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
}
