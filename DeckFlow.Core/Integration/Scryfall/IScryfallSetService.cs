namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Provides Scryfall set metadata and compact set packets for deck-building prompts.
/// </summary>
public interface IScryfallSetService
{
    /// <summary>
    /// Returns the playable Scryfall set catalog used by set-packet selection.
    /// </summary>
    Task<IReadOnlyList<ScryfallSetOption>> GetSetsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds a compact prompt packet for selected Scryfall sets.
    /// </summary>
    /// <param name="setCodes">Scryfall set codes to include.</param>
    /// <param name="commanderColorIdentity">Optional commander color identity used to restrict candidate cards.</param>
    /// <param name="cancellationToken">Token used to cancel Scryfall and mechanic lookups.</param>
    /// <returns>A compact prompt packet containing set notes, mechanics, and candidate cards.</returns>
    Task<string> BuildSetPacketAsync(
        IReadOnlyList<string> setCodes,
        IReadOnlyList<string>? commanderColorIdentity = null,
        CancellationToken cancellationToken = default);
}
