using System.Collections.Concurrent;
using System.Collections.ObjectModel;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Reports stale run data and skipped folders in the current Workbench scope.</summary>
public sealed class AgentWorkbenchReadStatus
{
    private readonly ConcurrentDictionary<(Guid RunId, string Kind), DateTimeOffset> _staleReads = new();

    /// <summary>The number of folders omitted from the last successful listing.</summary>
    public int SkippedRunFolders { get; private set; }

    /// <summary>The earliest read time among the stale reads for each affected run.</summary>
    public IReadOnlyDictionary<Guid, DateTimeOffset> StaleRuns =>
        new ReadOnlyDictionary<Guid, DateTimeOffset>(_staleReads.ToArray()
            .GroupBy(read => read.Key.RunId)
            .ToDictionary(run => run.Key, run => run.Min(read => read.Value)));

    internal void MarkStale(Guid runId, string kind, DateTimeOffset readAt) => _staleReads[(runId, kind)] = readAt;

    internal void ClearStale(Guid runId, string kind) => _staleReads.TryRemove((runId, kind), out _);

    internal bool IsStale(Guid runId, string kind) => _staleReads.ContainsKey((runId, kind));

    internal void SetSkipped(int count) => SkippedRunFolders = count;
}
