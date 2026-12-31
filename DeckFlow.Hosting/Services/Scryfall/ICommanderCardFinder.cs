namespace DeckFlow.Web.Services;

/// <summary>Finds Commander card choices by name and color identity.</summary>
public interface ICommanderCardFinder
{
    /// <summary>Resolves the commanders and returns their combined color identity in WUBRG order.</summary>
    /// <exception cref="System.Net.Http.HttpRequestException">
    /// A Scryfall request fails or times out, or the card collection response contains no data.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A commander name is blank, the commander cannot be found, or its color identity is missing.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancels the operation.</exception>
    Task<IReadOnlyList<string>> GetColorIdentityAsync(
        IReadOnlyList<string> commanderNames, CancellationToken cancellationToken = default);

    /// <summary>Suggests matching cards within the supplied color identity.</summary>
    /// <exception cref="System.Net.Http.HttpRequestException">
    /// A Scryfall request fails or times out, or the card search response contains no data.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancels the operation.</exception>
    Task<IReadOnlyList<CommanderCardChoice>> SuggestAsync(
        string text, IReadOnlyList<string> colorIdentity, CancellationToken cancellationToken = default);

    /// <summary>Resolves typed names and reports any that cannot be selected.</summary>
    /// <exception cref="System.Net.Http.HttpRequestException">
    /// A Scryfall request fails or times out, or the card collection response contains no data.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancels the operation.</exception>
    Task<CommanderCardLookup> ResolveAsync(
        IReadOnlyList<string> names, IReadOnlyList<string> colorIdentity, CancellationToken cancellationToken = default);
}
