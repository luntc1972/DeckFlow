using System.Collections.Concurrent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Reports stale run data and skipped folders in the current Workbench scope.</summary>
public sealed class AgentWorkbenchReadStatus
{
    private readonly ConcurrentDictionary<(Guid RunId, string Kind), DateTimeOffset> _staleReads = new();

    /// <summary>The number of folders omitted from the last successful listing.</summary>
    public int SkippedRunFolders { get; private set; }

    /// <summary>Returns the time of the last successful read of this kind if it is stale.</summary>
    internal DateTimeOffset? GetStaleSince(Guid runId, string kind) =>
        _staleReads.TryGetValue((runId, kind), out var readAt) ? readAt : null;

    internal void MarkStale(Guid runId, string kind, DateTimeOffset readAt) => _staleReads[(runId, kind)] = readAt;

    internal void ClearStale(Guid runId, string kind) => _staleReads.TryRemove((runId, kind), out _);

    internal bool IsStale(Guid runId, string kind) => _staleReads.ContainsKey((runId, kind));

    internal void SetSkipped(int count) => SkippedRunFolders = count;
}
