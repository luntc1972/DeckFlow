using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class AgentFirstActionCheck(AgentRunStoreReader reader)
{
    internal bool? Read(Guid runId) =>
        reader.ReadRun(runId).Value is { } state
            ? state.Reservations.Count > 0 || state.Decisions.Count > 0 || state.Finalization is not null
            : null;
}
