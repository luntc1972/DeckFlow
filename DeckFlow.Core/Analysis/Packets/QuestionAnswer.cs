using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// A single question/answer pair from the deck-analysis response, including the question number, original question text, the AI's answer, and the basis it cites.
/// </summary>
public sealed class QuestionAnswer
{
    /// <summary>
    /// One-based question number from the judge-question checklist.
    /// </summary>
    [JsonPropertyName("question_number")]
    public int QuestionNumber { get; init; }

    /// <summary>
    /// Original question text answered by the prompt.
    /// </summary>
    [JsonPropertyName("question")]
    public string Question { get; init; } = string.Empty;

    /// <summary>
    /// Prompt answer to the checklist question.
    /// </summary>
    [JsonPropertyName("answer")]
    public string Answer { get; init; } = string.Empty;

    /// <summary>
    /// Evidence or reasoning the prompt cites for the answer.
    /// </summary>
    [JsonPropertyName("basis")]
    public string Basis { get; init; } = string.Empty;
}
