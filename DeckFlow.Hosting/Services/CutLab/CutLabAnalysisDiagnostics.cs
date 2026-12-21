using DeckFlow.Core.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>
/// Web wording for typed-analysis failures: upstream Scryfall messages and the pool-size advice that
/// mentions Moxfield, the Bridge extension and the intake checkboxes.
/// </summary>
internal sealed class CutLabAnalysisDiagnostics : ICutLabAnalysisDiagnostics
{
    public static CutLabAnalysisDiagnostics Instance { get; } = new();

    /// <inheritdoc />
    public string DescribeLookupFailure(HttpRequestException exception)
        => UpstreamErrorMessageBuilder.BuildScryfallMessage(exception);

    /// <inheritdoc />
    public string DescribeRejectedPool(
        int nonCommanderCardCount,
        BoardCounts boardCounts,
        bool commanderResolved,
        CutLabBoardSelection boardSelection)
        => CutLabPoolValidator.DescribeRejection(nonCommanderCardCount, boardCounts, commanderResolved, boardSelection);
}
