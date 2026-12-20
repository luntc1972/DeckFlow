using DeckFlow.Core.CutLab;
using DeckFlow.Core.Models;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>
/// Typed Cut Lab analysis entry point. Accepts already-loaded deck entries so callers that hold
/// stored cards (the agent) skip source loading and hidden-field serialization, while the Web page
/// adapter keeps owning imports and the round-trip session JSON.
/// </summary>
public interface ICutLabAnalysisService
{
    /// <summary>Analyzes the supplied entries and returns the working-session analysis without page serialization.</summary>
    /// <param name="entries">Deck entries in input order. The collection is not modified.</param>
    /// <param name="options">Explicit analysis inputs: board toggles, commander, bracket, plan, and prior state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CutLabAnalysisResult> AnalyzeAsync(
        IReadOnlyList<DeckEntry> entries,
        CutLabAnalysisOptions options,
        CancellationToken cancellationToken = default);
}
