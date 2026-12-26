using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal sealed record AgentRunDraftFile(Guid Id, AgentRunDraftState Fields, int Step, DateTimeOffset SavedAtUtc,
    long SaveCounter, Guid SavingSessionId);
