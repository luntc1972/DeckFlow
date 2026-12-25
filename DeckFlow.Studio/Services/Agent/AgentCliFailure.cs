namespace DeckFlow.Studio.Services.Agent;

/// <summary>A CLI failure prepared for display in Studio.</summary>
/// <param name="Sentence">The Studio explanation.</param>
/// <param name="CliErrorCode">The validated CLI error code, or "none".</param>
/// <param name="CorrelationId">The operation identifier shared with the log.</param>
/// <param name="Details">The sanitized diagnostic fields.</param>
public sealed record AgentCliFailure(
    string Sentence,
    string CliErrorCode,
    Guid CorrelationId,
    IReadOnlyList<AgentCliFailureDetail> Details)
{
    /// <summary>The scrubbed unresolved initial-deck card names.</summary>
    public IReadOnlyList<string> UnresolvedCards { get; init; } = [];
}
