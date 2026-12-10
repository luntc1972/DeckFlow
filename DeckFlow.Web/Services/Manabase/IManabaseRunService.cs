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
}
