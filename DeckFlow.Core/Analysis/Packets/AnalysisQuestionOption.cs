namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// Represents a single selectable analysis question in the ChatGPT workflow.
/// </summary>
/// <param name="Id">Stable question identifier posted by the workflow form.</param>
/// <param name="Text">Prompt question text shown to the user and sent to ChatGPT.</param>
public sealed record AnalysisQuestionOption(
    string Id,
    string Text);
