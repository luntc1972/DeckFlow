using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class AgentRunFeedProducer(AgentRunStoreReader reader, AgentRunFeedLedger ledger)
{
    internal AgentRunFeedCheck Check(Guid runId)
    {
        var read = reader.ReadRun(runId);
        if (read.Value is not { } state)
        {
            return new(read.Status, read.ReadAt, null, false);
        }

        var entries = new List<AgentRunFeedEntry>(state.RevisionPreviews.Count + state.Decisions.Count);
        foreach (var (previewId, hash) in state.RevisionPreviews.OrderBy(preview => preview.Key, StringComparer.Ordinal))
        {
            entries.Add(new($"proposal:{previewId}:{hash}", AgentRunFeedEventKind.ProposalStored, previewId, null));
        }

        for (var index = 0; index < state.Decisions.Count; index++)
        {
            entries.Add(new(FormattableString.Invariant($"decision:{index}"), AgentRunFeedEventKind.DecisionRecorded,
                null, state.Decisions[index].RevisionId));
        }

        ledger.Append(runId, entries);
        return new(read.Status, read.ReadAt, state.CurrentRevisionId, state.Finalization is not null);
    }
}
