using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Measures prepared swaps and evaluates their evidence.</summary>
public interface ISwapTestRunner
{
    /// <summary>Tests the prepared variants with paired games and optional interaction corrections.</summary>
    SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tutorTargets = null,
        CancellationToken cancellationToken = default);
}
