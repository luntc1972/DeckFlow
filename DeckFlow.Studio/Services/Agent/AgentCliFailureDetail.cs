namespace DeckFlow.Studio.Services.Agent;

/// <summary>A sanitized field shown in CLI failure details.</summary>
/// <param name="Label">The field label.</param>
/// <param name="Value">The sanitized field value.</param>
public sealed record AgentCliFailureDetail(string Label, string Value);
