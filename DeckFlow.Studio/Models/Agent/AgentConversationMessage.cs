namespace DeckFlow.Studio.Models.Agent;

/// <summary>A user-visible conversation entry.</summary>
/// <param name="Role">The speaker or source label.</param>
/// <param name="Text">The display text.</param>
/// <param name="Timestamp">The time of the entry.</param>
/// <param name="Kind">The kind of conversation entry.</param>
public sealed record AgentConversationMessage(
    string Role,
    string Text,
    DateTimeOffset Timestamp,
    AgentConversationKind Kind);
