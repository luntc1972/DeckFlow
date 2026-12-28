namespace DeckFlow.Studio.Models.Agent;

/// <summary>Explains a disabled decision and identifies the evaluation rows behind it.</summary>
internal sealed record AgentAcceptBlock(string Sentence, IReadOnlyList<(string Text, string? RowId)> Links)
{
    internal const string CountsPrefix = "Accept is off: ";
}
