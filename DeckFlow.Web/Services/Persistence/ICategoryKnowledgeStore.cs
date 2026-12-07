using DeckFlow.Core.Reporting;

namespace DeckFlow.Web.Services;

/// <summary>
/// Persists and queries card-category observations and processed deck metadata.
/// </summary>
public interface ICategoryKnowledgeStore : ICategoryKnowledgeReader, ICategoryObservationWriter, IHarvestJobStore, IHarvestStatsStore
{
    /// <summary>Returns per-deck card-category memberships from decks led by the specified commander.</summary>
    Task<IReadOnlyList<CategoryDeckMembership>> GetCategoryDeckMembershipForCommanderAsync(string commanderName, CancellationToken cancellationToken = default);
}
