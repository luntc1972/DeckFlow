using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>Runs mana-base analysis with the shared request normalization and bracket policy.</summary>
public interface IManabaseRunService
{
    /// <summary>Reports focused-tier availability.</summary>
    bool IsFocusedTierEnabled();

    /// <summary>Reports community-baseline availability.</summary>
    bool IsBaselineFlagEnabled();

    /// <summary>Normalizes request knobs for the supplied focused-tier availability.</summary>
    void NormalizeKnobs(ManabaseRequest request, bool focusedTierEnabled);

    /// <summary>Checks whether a bracket is supported.</summary>
    bool IsValidBracket(int bracket);

    /// <summary>Normalizes the request and analyzes it with optional stage timing diagnostics.</summary>
    Task<ManabaseRunResult> RunAsync(
        ManabaseRequest request,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Normalizes the request and analyzes an already loaded deck with the same feature flags,
    /// knob normalization and bracket policy as <see cref="RunAsync"/>.
    /// </summary>
    /// <param name="request">The request. Its deck source still feeds automatic bracket classification.</param>
    /// <param name="loadedDeck">The loaded deck that analysis consumes in place of the request's deck source.</param>
    /// <param name="stageTracker">Optional stage timing tracker.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<ManabaseRunResult> RunLoadedDeckAsync(
        ManabaseRequest request,
        DeckSourceLoadResult loadedDeck,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default);
}
