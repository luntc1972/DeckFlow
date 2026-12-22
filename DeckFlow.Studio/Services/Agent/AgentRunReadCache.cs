using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Stores the last successful read of each run value in the current scope.</summary>
internal sealed class AgentRunReadCache
{
    private readonly ConcurrentDictionary<(Guid RunId, string Kind), (object? Value, DateTimeOffset ReadAt)> _entries = new();

    internal void Remember<T>(Guid runId, string kind, T value, DateTimeOffset readAt) =>
        _entries[(runId, kind)] = (value, readAt);

    internal bool TryGet<T>(Guid runId, string kind, [MaybeNullWhen(false)] out T value, out DateTimeOffset readAt)
    {
        if (_entries.TryGetValue((runId, kind), out var entry) && entry.Value is T cached)
        {
            value = cached;
            readAt = entry.ReadAt;
            return true;
        }

        value = default;
        readAt = default;
        return false;
    }
}
