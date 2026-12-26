namespace DeckFlow.Studio.Services.Agent;

/// <summary>Identifies a saved wizard draft and supplies its library row label.</summary>
/// <param name="Id">The saved draft identifier.</param>
/// <param name="DeckLabel">The deck and mode shown in the library.</param>
/// <param name="SavedAtUtc">The time of the last successful save.</param>
public sealed record AgentRunDraftSummary(Guid Id, string DeckLabel, DateTimeOffset SavedAtUtc);
