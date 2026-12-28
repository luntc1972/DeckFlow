using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class AgentRunFeedProducer(AgentRunStoreReader reader, AgentRunFeedLedger ledger)
{
    internal AgentRunFeedCheck Check(Guid runId) => Check(runId, reader.ReadRun(runId));

    internal AgentRunFeedCheck Check(Guid runId, AgentRunRead<AgentRunState> read)
    {
        if (read.Value is not { } state)
        {
            return new(read.Status, read.ReadAt, null, false);
        }

        var previews = state.RevisionPreviews ?? Enumerable.Empty<KeyValuePair<string, string>>();
        var decisions = state.Decisions ?? [];
        var entries = new List<AgentRunFeedEntry>();
        foreach (var (previewId, hash) in previews.OrderBy(preview => preview.Key, StringComparer.Ordinal))
        {
            if (hash is not null)
            {
                entries.Add(new($"proposal:{previewId}:{hash}", AgentRunFeedEventKind.ProposalStored, previewId, null));
            }
        }

        for (var index = 0; index < decisions.Count; index++)
        {
            if (decisions[index] is { } decision)
            {
                entries.Add(new(FormattableString.Invariant($"decision:{index}"), AgentRunFeedEventKind.DecisionRecorded,
                    null, decision.RevisionId));
            }
        }

        ledger.Append(runId, entries);
        return new(read.Status, read.ReadAt, state.CurrentRevisionId, state.Finalization is not null);
    }
}
