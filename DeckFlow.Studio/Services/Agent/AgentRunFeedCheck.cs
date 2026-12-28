using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal sealed record AgentRunFeedCheck(
    AgentRunReadStatus Status,
    DateTimeOffset ReadAt,
    Guid? CurrentRevisionId,
    bool IsFinished);
