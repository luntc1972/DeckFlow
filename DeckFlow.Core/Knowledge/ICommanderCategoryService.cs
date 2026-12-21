namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Provides cached insights about commander category usage.
/// </summary>
public interface ICommanderCategoryService
{
    /// <summary>
    /// Retrieves category usage for the specified commander.
    /// </summary>
    Task<CommanderCategoryResult> LookupAsync(string commanderName, CancellationToken cancellationToken = default, bool includeProcessedDeckCount = true);
}
