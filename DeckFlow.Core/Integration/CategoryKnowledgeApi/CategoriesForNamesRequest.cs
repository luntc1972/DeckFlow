namespace DeckFlow.Core.Integration.CategoryKnowledgeApi;

/// <summary>
/// Batch category lookup request. Both option fields must be set together or both left null.
/// </summary>
/// <param name="Names">Card names to resolve.</param>
/// <param name="MinimumObservationShare">Optional minimum observation share, 0 to 1.</param>
/// <param name="MaximumCategoriesPerCard">Optional maximum categories kept per card.</param>
public sealed record CategoriesForNamesRequest(
    IReadOnlyList<string> Names,
    double? MinimumObservationShare,
    int? MaximumCategoriesPerCard);
