namespace DeckFlow.Core.CutLab;

/// <summary>Plain host-neutral diagnostics used when a host supplies none.</summary>
internal sealed class DefaultCutLabAnalysisDiagnostics : ICutLabAnalysisDiagnostics
{
    public static DefaultCutLabAnalysisDiagnostics Instance { get; } = new();

    /// <inheritdoc />
    public string DescribeLookupFailure(HttpRequestException exception)
        => "Scryfall could not be reached right now. Try again shortly.";

    /// <inheritdoc />
    public string DescribeRejectedPool(
        int nonCommanderCardCount,
        BoardCounts boardCounts,
        bool commanderResolved,
        CutLabBoardSelection boardSelection)
        => $"This pool has {nonCommanderCardCount} non-commander cards. Cut Lab supports {CutLabPoolRules.MinPoolCards} to {CutLabPoolRules.MaxPoolCards}.";
}
