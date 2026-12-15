using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Services;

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

/// <summary>
/// Serves the embedded Commander named ban list.
/// </summary>
public sealed class CommanderBanListService : ICommanderBanListService
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetBannedCardsAsync(CancellationToken cancellationToken = default)
        => cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<IReadOnlyList<string>>(cancellationToken)
            : Task.FromResult(CommanderBanRuleset.LoadEmbedded().NamedBans);
}
