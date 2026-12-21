using DeckFlow.Core.Knowledge;

namespace DeckFlow.Web.Services;

/// <summary>
/// Persists and queries card-category observations and processed deck metadata.
/// </summary>
public interface ICategoryKnowledgeStore : ICategoryKnowledgeReader, ICategoryObservationWriter, IHarvestJobStore, IHarvestStatsStore
{
}
