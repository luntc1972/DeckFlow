using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Core.Storage;
using DeckFlow.Web.Services;
using Microsoft.Data.Sqlite;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommandKnowledgeReader(string path) : ICategoryKnowledgeReader
{
    private readonly CategoryKnowledgeRepository _repository = new(new RelationalDatabaseConnection(
        RelationalDatabaseProvider.Sqlite,
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString()));

    /// <inheritdoc />
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null,
        CancellationToken cancellationToken = default) =>
        _repository.GetCategoryRowsForCardAsync(cardName, boardFilter, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName,
        CancellationToken cancellationToken = default) =>
        _repository.GetCategoryRowsForCommanderAsync(commanderName, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows,
        CancellationToken cancellationToken = default) =>
        _repository.GetCategoryRowsForCommanderAsync(commanderName, maxRows, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName,
        CancellationToken cancellationToken = default) =>
        _repository.GetCategoryDeckCountsForCommanderAsync(commanderName, cancellationToken);

    /// <inheritdoc />
    public Task<CommanderCategoryKnowledge> GetCommanderCategoryKnowledgeAsync(string commanderName,
        CancellationToken cancellationToken = default) =>
        _repository.GetCommanderCategoryKnowledgeAsync(commanderName, cancellationToken);

    /// <inheritdoc />
    public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default) =>
        _repository.GetProcessedDeckCountAsync(cancellationToken);

    /// <inheritdoc />
    public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default) =>
        _repository.GetCommanderDeckCountAsync(commanderName, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default) =>
        _repository.GetCategoriesAsync(cardName, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName,
        CancellationToken cancellationToken = default) =>
        _repository.GetCategoryDeckCountsAsync(cardName, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames,
        CancellationToken cancellationToken = default) =>
        _repository.GetCategoriesForNamesAsync(cardNames, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames,
        CategoryLookupOptions options, CancellationToken cancellationToken = default) =>
        _repository.GetCategoriesForNamesAsync(cardNames, options, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default) =>
        _repository.GetBoardRolesForNamesAsync(cardNames, board, options, cancellationToken);

    /// <inheritdoc />
    public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null,
        CancellationToken cancellationToken = default) =>
        _repository.GetCardDeckTotalsAsync(cardName, boardFilter, cancellationToken);
}
