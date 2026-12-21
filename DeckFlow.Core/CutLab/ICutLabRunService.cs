namespace DeckFlow.Core.CutLab;

/// <summary>Runs the shared Cut Lab workflow: deck-source intake, analysis, and session-state serialization.</summary>
public interface ICutLabRunService
{
    /// <summary>Loads a reconciled deck source, analyzes it, and serializes the resulting session state.</summary>
    /// <param name="deckSource">Reconciled deck URL or pasted text; blank input yields an empty result.</param>
    /// <param name="options">Analysis options; an explicit <see cref="CutLabAnalysisOptions.PriorState"/> wins over <paramref name="priorStateJson"/>.</param>
    /// <param name="priorStateJson">Optional serialized prior working-session state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The run result; failures are reported through <see cref="CutLabRunResult.ErrorMessage"/>.</returns>
    Task<CutLabRunResult> RunAsync(
        string? deckSource,
        CutLabAnalysisOptions options,
        string? priorStateJson = null,
        CancellationToken cancellationToken = default);
}
