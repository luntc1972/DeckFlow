using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Runs the real swap simulation with small batches for tests of orchestration.</summary>
internal sealed class SmallSwapTestRunner(ISwapInteractionService interaction) : ISwapTestRunner
{
    private readonly SwapTestRunner _runner = new(interaction);

    /// <inheritdoc />
    public SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tutorTargets = null,
        CancellationToken cancellationToken = default) =>
        _runner.Run(prepared, bracket, seed, 20, 5, ownerCorrections, tutorTargets, cancellationToken);
}
