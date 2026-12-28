namespace DeckFlow.Studio.Models.Agent;

/// <summary>Describes the freshness of the open run's stored state.</summary>
/// <param name="LastCheck">The start time of the last completed check.</param>
/// <param name="LastSuccess">The read time of the last check confirmed by the page.</param>
/// <param name="LastCheckFailed">Whether the last completed check failed or was unconfirmed.</param>
public sealed record AgentRunFeedStatus(DateTimeOffset? LastCheck, DateTimeOffset? LastSuccess, bool LastCheckFailed);
