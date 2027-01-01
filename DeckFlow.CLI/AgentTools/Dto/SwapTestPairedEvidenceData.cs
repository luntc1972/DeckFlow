using System.Text.Json.Serialization;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Reports paired outcomes and the interval for the win-rate difference.</summary>
internal sealed class SwapTestPairedEvidenceData(PairedWinEvidence evidence)
{
    public int Games { get; } = evidence.Counts.Games;
    public int BothWin { get; } = evidence.Counts.BothWin;
    public int BeforeOnly { get; } = evidence.Counts.BeforeOnly;
    public int AfterOnly { get; } = evidence.Counts.AfterOnly;
    public int NeitherWin { get; } = evidence.Counts.NeitherWin;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AccessedEither { get; } = evidence.AccessedEither;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SwapTestAccessedOutcomesData? AccessedOutcomes { get; } =
        evidence.AccessedOutcomes is { } counts ? new(counts.BothWin, counts.BeforeOnly, counts.AfterOnly, counts.NeitherWin) : null;

    public double LowerPercentagePoints { get; } = 100 * evidence.Interval.Lower;
    public double UpperPercentagePoints { get; } = 100 * evidence.Interval.Upper;
}
