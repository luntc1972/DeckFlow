using System.Text.Json.Serialization;
using DeckFlow.Core.Analysis;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// Returns the results of a deck-analysis packet build.
/// </summary>
public sealed record DeckAnalysisPacketResult(
    string InputSummary,
    string SuggestedChatTitle,
    string DeckProfileSchemaJson,
    string? ReferenceText,
    string? AnalysisPromptText,
    string? SetUpgradePromptText,
    string? RequestContextText,
    string? TimingSummary,
    DeckAnalysisResponse? AnalysisResponse = null,
    SetUpgradeResponse? SetUpgradeResponse = null,
    string? ImportWarning = null,
    string? ResolvedCommanderName = null,
    string? DecklistText = null,
    IReadOnlyDictionary<string, string>? SetUpgradeCardText = null,
    DeckMultiAxisScore? Score = null,
    InteractionAudit? InteractionAudit = null,
    WinConMap? WinConMap = null)
{
    /// <summary>Coverage of the inputs used to compute a fresh score.</summary>
    [JsonIgnore]
    public AnalysisScoreInputCoverage? ScoreInputCoverage { get; init; }
}
