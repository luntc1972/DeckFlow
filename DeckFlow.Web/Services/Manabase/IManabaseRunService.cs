using DeckFlow.Web.Models;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>Runs mana-base analysis with the shared request normalization and bracket policy.</summary>
public interface IManabaseRunService
{
    /// <summary>Normalizes the request and analyzes it with optional stage timing diagnostics.</summary>
    Task<ManabaseRunResult> RunAsync(
        ManabaseRequest request,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default);
}
