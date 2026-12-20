namespace DeckFlow.Core.CutLab;

/// <summary>
/// Describes analyzer failures in host-specific words. The analyzer decides that a lookup failed or a pool is
/// rejected. The host supplies the user-facing message so upstream and import advice stay out of Core.
/// </summary>
public interface ICutLabAnalysisDiagnostics
{
    /// <summary>Describes a card lookup that failed with an HTTP error.</summary>
    /// <param name="exception">The lookup failure.</param>
    /// <returns>The message returned as the analysis error.</returns>
    string DescribeLookupFailure(HttpRequestException exception);

    /// <summary>Describes a pool whose size the analyzer rejected.</summary>
    /// <param name="nonCommanderCardCount">Non-commander pool card count that was rejected.</param>
    /// <param name="boardCounts">Per-board counts of the analyzed pool.</param>
    /// <param name="commanderResolved">Whether at least one commander has been identified.</param>
    /// <param name="boardSelection">Loaded board quantities and inclusion choices.</param>
    /// <returns>The message returned as the analysis error.</returns>
    string DescribeRejectedPool(
        int nonCommanderCardCount,
        BoardCounts boardCounts,
        bool commanderResolved,
        CutLabBoardSelection boardSelection);
}
