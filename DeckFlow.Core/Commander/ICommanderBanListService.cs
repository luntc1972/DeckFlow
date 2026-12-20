namespace DeckFlow.Core.Commander;

/// <summary>
/// Provides the embedded Commander named ban list.
/// </summary>
public interface ICommanderBanListService
{
    /// <summary>
    /// Returns the named banned-card entries from the embedded Commander ruleset.
    /// </summary>
    Task<IReadOnlyList<string>> GetBannedCardsAsync(CancellationToken cancellationToken = default);
}
