namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// Groups related analysis questions under a shared heading.
/// </summary>
/// <param name="Id">Stable bucket identifier used for grouping and rendering.</param>
/// <param name="Label">Display label for the question bucket.</param>
/// <param name="Questions">Questions included in the bucket.</param>
public sealed record AnalysisQuestionBucket(
    string Id,
    string Label,
    IReadOnlyList<AnalysisQuestionOption> Questions);
