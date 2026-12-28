using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed record AgentRunFeedEntry(
    string Key,
    AgentRunFeedEventKind Kind,
    string? PreviewId,
    Guid? RevisionId);
