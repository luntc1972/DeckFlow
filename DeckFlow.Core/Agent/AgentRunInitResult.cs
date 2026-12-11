namespace DeckFlow.Core.Agent;

/// <summary>
/// Initialization either returns a complete seal or a stable error.
/// </summary>
public sealed record AgentRunInitResult
{
    /// <summary>Sealed run specification on success.</summary>
    public AgentRunSpec? Spec { get; init; }

    /// <summary>Stable rejection code when no seal is produced.</summary>
    public AgentErrorCode? Error { get; init; }
}
