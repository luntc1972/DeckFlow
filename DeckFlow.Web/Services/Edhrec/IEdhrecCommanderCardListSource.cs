namespace DeckFlow.Web.Services.Edhrec;

/// <summary>Fetches ordered card lists from a commander's EDHREC page.</summary>
public interface IEdhrecCommanderCardListSource
{
    /// <summary>Fetches a supported bracket page, falling back to the unfiltered page when needed.</summary>
    /// <param name="commanderNames">The run's commanders. EDHREC lookup requires exactly one.</param>
    /// <param name="bracketSlug">The optional EDHREC bracket slug.</param>
    /// <param name="cancellationToken">The caller's cancellation or observation deadline token.</param>
    /// <returns>The ordered entries and the page or failure information for the fetch.</returns>
    Task<EdhrecCommanderCardListResult> GetCardListsAsync(
        IReadOnlyList<string> commanderNames, string? bracketSlug = null, CancellationToken cancellationToken = default);
}
