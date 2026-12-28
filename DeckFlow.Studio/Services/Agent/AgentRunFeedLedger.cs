using System.Collections.Concurrent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class AgentRunFeedLedger : IAgentRunFeed
{
    private readonly Guid _epoch = Guid.NewGuid();
    private readonly ConcurrentDictionary<Guid, RunFeed> _runs = new();

    internal void Append(Guid runId, IReadOnlyList<AgentRunFeedEntry> entries)
    {
        var run = _runs.GetOrAdd(runId, static _ => new RunFeed());
        lock (run.Gate)
        {
            foreach (var entry in entries)
            {
                if (run.Keys.Add(entry.Key))
                {
                    run.Events.Add(new AgentRunFeedEvent
                    {
                        Sequence = run.Events.Count + 1L,
                        Kind = entry.Kind,
                        PreviewId = entry.PreviewId,
                        RevisionId = entry.RevisionId
                    });
                }
            }
        }
    }

    /// <inheritdoc />
    public AgentRunFeedPage Read(Guid runId, AgentRunFeedCursor? after)
    {
        if (!_runs.TryGetValue(runId, out var run))
        {
            return ReadPage([], after);
        }

        lock (run.Gate)
        {
            return ReadPage(run.Events, after);
        }
    }

    private AgentRunFeedPage ReadPage(List<AgentRunFeedEvent> events, AgentRunFeedCursor? after)
    {
        var resyncRequired = after is not null &&
            (after.Epoch != _epoch || after.Sequence < 0 || after.Sequence > events.Count);
        return new AgentRunFeedPage
        {
            Epoch = _epoch,
            LatestSequence = events.Count,
            ResyncRequired = resyncRequired,
            Events = after is null || resyncRequired ? [] : events.Skip((int)after.Sequence).ToArray()
        };
    }

    private sealed class RunFeed
    {
        internal object Gate { get; } = new();
        internal HashSet<string> Keys { get; } = new(StringComparer.Ordinal);
        internal List<AgentRunFeedEvent> Events { get; } = new();
    }
}
