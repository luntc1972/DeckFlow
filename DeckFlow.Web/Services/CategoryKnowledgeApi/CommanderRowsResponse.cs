using DeckFlow.Core.Reporting;

namespace DeckFlow.Web.Services.CategoryKnowledgeApi;

/// <summary>
/// Commander category rows, capped at <see cref="CategoryKnowledgeApiLimits.MaxCommanderRows"/>.
/// </summary>
/// <param name="Rows">Rows in aggregate order, at most the cap.</param>
/// <param name="Truncated">True when the store held more rows than the cap.</param>
public sealed record CommanderRowsResponse(IReadOnlyList<CategoryKnowledgeRow> Rows, bool Truncated);
