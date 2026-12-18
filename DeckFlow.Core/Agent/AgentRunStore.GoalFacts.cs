using System.Text.Json;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    private const string GoalFactsSnapshotSchema = "agent-goal-facts-v1";

    /// <summary>Identifies the run's pinned facts independently of the measured revisions.</summary>
    public static string GoalFactsSnapshotId(Guid runId) =>
        AgentHash.Sha256(CanonicalBytes(new { runId, schema = GoalFactsSnapshotSchema }));

    /// <summary>Loads pinned facts, fetches extensions, and returns the merged snapshot.</summary>
    public async Task<(TResult Result, AgentPinnedGoalFacts Facts)> WithPinnedGoalFactsAsync<TResult>(
        string runId, Func<AgentPinnedGoalFacts, Task<TResult>> fetch, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var opened = WithRun(runId, (runDirectory, _) =>
        {
            if (!Directory.Exists(runDirectory))
            {
                return AgentRunStoreResult<string>.Failure(AgentErrorCode.StateMissing);
            }

            return AgentRunStoreResult<string>.Success(runDirectory);
        });
        var directory = opened.Value ?? throw new StoreException(opened.Error ?? AgentErrorCode.StateMissing);

        var lockPath = ChildPath(directory, GoalFactsSnapshotSchema + ".lock");
        var path = ChildPath(directory, GoalFactsSnapshotSchema + ".json");
        var facts = await WithGoalFactsLockAsync(lockPath, () => ReadFacts(GetAttributes(path) is not null),
            cancellationToken).ConfigureAwait(false);
        var result = await fetch(facts).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var merged = await WithGoalFactsLockAsync(lockPath, () =>
        {
            var exists = GetAttributes(path) is not null;
            var latest = ReadFacts(exists);
            var changed = false;
            foreach (var (id, fact) in facts.Castability)
            {
                changed |= latest.TryPinCastability(id, fact);
            }

            foreach (var (id, fact) in facts.RoleCount)
            {
                changed |= latest.TryPinRoleCount(id, fact);
            }

            if (changed)
            {
                WriteAtomically(path, CanonicalBytes(latest), replace: exists);
            }

            return latest;
        }, cancellationToken).ConfigureAwait(false);

        return (result, merged);

        AgentPinnedGoalFacts ReadFacts(bool exists) => exists
            ? JsonSerializer.Deserialize<AgentPinnedGoalFacts>(File.ReadAllBytes(path), JsonOptions)
                ?? throw new StoreException(AgentErrorCode.StateCorrupt)
            : new AgentPinnedGoalFacts();
    }

    private async Task<TResult> WithGoalFactsLockAsync<TResult>(
        string lockPath, Func<TResult> action, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileStream snapshotLock;
            try
            {
                snapshotLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception) when (IsSharingViolation(exception) || !OperatingSystem.IsWindows())
            {
                if (attempt == _retryCount)
                {
                    throw new StoreException(AgentErrorCode.RunLocked);
                }

                await Task.Delay(_retryDelay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            using (snapshotLock)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return action();
            }
        }
    }
}
