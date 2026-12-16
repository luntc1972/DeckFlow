using System.Text.Json;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    private const string GoalFactsSnapshotSchema = "agent-goal-facts-v1";

    /// <summary>Identifies the run's pinned facts independently of the measured revisions.</summary>
    public static string GoalFactsSnapshotId(Guid runId) =>
        Hash(CanonicalBytes(new { runId, schema = GoalFactsSnapshotSchema }));

    /// <summary>Reads and extends the run's pinned goal facts under a cross-process lock.</summary>
    public async Task<TResult> WithPinnedGoalFactsAsync<TResult>(
        string runId, Func<AgentPinnedGoalFacts, Task<TResult>> measure)
    {
        var opened = WithRun(runId, (runDirectory, _) =>
        {
            if (!Directory.Exists(runDirectory))
            {
                return AgentRunStoreResult<string>.Failure(AgentErrorCode.StateMissing);
            }

            return AgentRunStoreResult<string>.Success(runDirectory);
        });
        var directory = opened.Value ?? throw new StoreException(opened.Error ?? AgentErrorCode.StateMissing);

        // Why: Serialize cache misses without holding the run state lock during HTTP requests.
        var lockPath = ChildPath(directory, GoalFactsSnapshotSchema + ".lock");
        using var snapshotLock = RetryIo(
            () => new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None),
            sharingOnly: false);
        var path = ChildPath(directory, GoalFactsSnapshotSchema + ".json");
        var exists = GetAttributes(path) is not null;
        var facts = exists
            ? JsonSerializer.Deserialize<AgentPinnedGoalFacts>(File.ReadAllBytes(path), JsonOptions)
                ?? throw new StoreException(AgentErrorCode.StateCorrupt)
            : new AgentPinnedGoalFacts();
        var count = facts.Castability.Count + facts.RoleCount.Count;
        try
        {
            return await measure(facts).ConfigureAwait(false);
        }
        finally
        {
            if (facts.Castability.Count + facts.RoleCount.Count != count)
            {
                WriteAtomically(path, CanonicalBytes(facts), replace: exists);
            }
        }
    }
}

/// <summary>Card fact projections pinned for goal measurement in a single agent run.</summary>
public sealed record AgentPinnedGoalFacts
{
    /// <summary>Facts for exact canonical printing IDs, including confirmed incomplete results.</summary>
    public Dictionary<Guid, AgentCardFacts?> Castability { get; init; } = new();

    /// <summary>Role-assignment facts keyed by canonical card ID, including confirmed misses.</summary>
    public Dictionary<Guid, ScryfallCardData?> RoleCount { get; init; } = new();
}
