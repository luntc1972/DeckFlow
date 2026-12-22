using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Agent;

/// <summary>Lists committed agent runs without taking a run lock or modifying the store.</summary>
public sealed class AgentRunStoreReader
{
    private readonly string? _runRoot;
    private readonly IAgentRunRootProbe _rootProbe;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates a reader for the configured agent run root.</summary>
    /// <param name="runRoot">The configured root directory.</param>
    /// <param name="rootProbe">Classifies the root volume.</param>
    /// <param name="timeProvider">The time provider supplied by the caller.</param>
    public AgentRunStoreReader(string? runRoot, IAgentRunRootProbe rootProbe, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(rootProbe);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _runRoot = runRoot;
        _rootProbe = rootProbe;
        _timeProvider = timeProvider;
    }

    /// <summary>Lists summaries of committed runs and reports folders that could not be read as runs.</summary>
    public AgentRunListing ListRuns()
    {
        var root = AgentRunRootRules.Normalize(_runRoot);
        if (root is null || !AgentRunRootRules.IsAcceptedVolume(_rootProbe.GetVolume(root)))
        {
            return new AgentRunListing { Status = AgentRunReadStatus.RunRootRejected };
        }

        string[] folderNames;
        try
        {
            var runsDirectory = AgentRunStore.ResolveRunsDirectory(root);
            var attributes = AgentRunStore.GetAttributes(runsDirectory);
            if (attributes is null)
            {
                return new AgentRunListing { Status = AgentRunReadStatus.Ok };
            }

            if ((attributes.Value & FileAttributes.Directory) == 0)
            {
                return new AgentRunListing { Status = AgentRunReadStatus.Unreadable };
            }

            folderNames = Directory.EnumerateDirectories(runsDirectory)
                .Select(path => Path.GetFileName(path))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }
        catch (AgentRunStore.StoreException)
        {
            return new AgentRunListing { Status = AgentRunReadStatus.RunRootRejected };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new AgentRunListing { Status = AgentRunReadStatus.Unreadable };
        }

        var runs = new List<AgentRunSummary>();
        var skipped = new List<AgentRunFolderSkip>();

        foreach (var folderName in folderNames)
        {
            var reason = ReadRun(root, folderName, runs);
            if (reason is not null)
            {
                skipped.Add(new AgentRunFolderSkip { FolderName = folderName, Reason = reason });
            }
        }

        return new AgentRunListing
        {
            Status = AgentRunReadStatus.Ok,
            Runs = runs.OrderByDescending(run => run.LastActivity)
                .ThenBy(run => run.RunId.ToString("D"), StringComparer.Ordinal)
                .ToArray(),
            Skipped = skipped.ToArray(),
        };
    }

    private string? ReadRun(string root, string folderName, List<AgentRunSummary> runs)
    {
        if (!Guid.TryParseExact(folderName, "D", out var id) || id == Guid.Empty)
        {
            return "not a run folder name";
        }

        if (!string.Equals(folderName, id.ToString("D"), StringComparison.Ordinal))
        {
            return "not a canonical run folder name";
        }

        try
        {
            var state = AgentRunStore.ReadCommittedState(AgentRunStore.ResolveRunDirectory(root, id), id, verifyReferences: false);
            if (state is null)
            {
                return "state.json missing";
            }

            runs.Add(new AgentRunSummary
            {
                RunId = state.RunId,
                Mode = state.RunSpec.Mode,
                Pool = state.RunSpec.Pool.Mode,
                State = AgentRunBudgetRule.GetRunState(state, _timeProvider.GetUtcNow()),
                CurrentRevisionId = state.CurrentRevisionId,
                LastActivity = state.UpdatedAt,
            });
            return null;
        }
        // Why: Corrupt content can throw exceptions outside the store's own, and one bad folder must not hide the rest.
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return exception.GetType().Name;
        }
    }
}
