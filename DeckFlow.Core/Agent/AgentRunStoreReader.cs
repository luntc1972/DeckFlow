using System.Collections.Concurrent;
using System.Text.Json;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Agent;

/// <summary>Reads committed agent runs without taking a run lock or modifying the store.</summary>
public sealed class AgentRunStoreReader
{
    private const int CatalogCacheLimit = 4096;

    private readonly ConcurrentDictionary<string, JsonElement> _catalogBlobs = new(StringComparer.Ordinal);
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
        var (status, root, runsDirectory, _) = ResolveReadRoot();
        if (runsDirectory is null)
        {
            return new AgentRunListing { Status = status };
        }

        string[] folderNames;
        try
        {
            folderNames = Directory.EnumerateDirectories(runsDirectory)
                .Select(path => Path.GetFileName(path))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new AgentRunListing { Status = AgentRunReadStatus.Unreadable };
        }

        var runs = new List<AgentRunSummary>();
        var skipped = new List<AgentRunFolderSkip>();

        foreach (var folderName in folderNames)
        {
            var reason = ReadSummary(root!, folderName, runs);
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

    /// <summary>Reads the committed state of a run.</summary>
    public AgentRunRead<AgentRunState> ReadRun(Guid runId) => CaptureRun(runId, out _);

    /// <summary>Reads the names in a run's committed card catalog.</summary>
    public AgentRunRead<IReadOnlyDictionary<Guid, string>> ReadCardNames(Guid runId)
    {
        var read = CaptureRun(runId, out var runDirectory);
        if (read.Value is not { } state)
        {
            return new() { Status = read.Status, ReadAt = read.ReadAt, Detail = read.Detail };
        }

        var (names, detail) = ReadNames(state, runDirectory!);
        return new()
        {
            Status = names is null ? AgentRunReadStatus.Unreadable : AgentRunReadStatus.Ok,
            Value = names,
            ReadAt = read.ReadAt,
            Detail = detail,
        };
    }

    private (AgentRunReadStatus Status, string? Root, string? RunsDirectory, string? Detail) ResolveReadRoot()
    {
        var root = AgentRunRootRules.Normalize(_runRoot);
        if (root is null || !AgentRunRootRules.IsAcceptedVolume(_rootProbe.GetVolume(root)))
        {
            return (AgentRunReadStatus.RunRootRejected, null, null, null);
        }

        try
        {
            var runsDirectory = AgentRunStore.ResolveRunsDirectory(root);
            return AgentRunStore.GetAttributes(runsDirectory) switch
            {
                null => (AgentRunReadStatus.Ok, root, null, null),
                { } attributes when (attributes & FileAttributes.Directory) != 0 => (AgentRunReadStatus.Ok, root, runsDirectory, null),
                _ => (AgentRunReadStatus.Unreadable, null, null, null),
            };
        }
        catch (AgentRunStore.StoreException exception)
        {
            return (AgentRunReadStatus.RunRootRejected, null, null, exception.GetType().Name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (AgentRunReadStatus.Unreadable, null, null, exception.GetType().Name);
        }
    }

    private AgentRunRead<AgentRunState> CaptureRun(Guid runId, out string? runDirectory)
    {
        var readAt = _timeProvider.GetUtcNow();
        runDirectory = null;
        if (runId == Guid.Empty)
        {
            return new() { Status = AgentRunReadStatus.NotFound, ReadAt = readAt };
        }

        var (status, root, runsDirectory, detail) = ResolveReadRoot();
        if (runsDirectory is null)
        {
            return new()
            {
                Status = status == AgentRunReadStatus.Ok ? AgentRunReadStatus.NotFound : status,
                ReadAt = readAt,
                Detail = detail,
            };
        }

        try
        {
            var state = CaptureState(root!, runId, out runDirectory);
            if (runDirectory is null)
            {
                return new() { Status = AgentRunReadStatus.NotFound, ReadAt = readAt };
            }

            return state is null
                ? new() { Status = AgentRunReadStatus.Unreadable, ReadAt = readAt, Detail = "state.json missing" }
                : new() { Status = AgentRunReadStatus.Ok, Value = state, ReadAt = readAt };
        }
        catch (Exception exception) when (exception is AgentRunStore.StoreException or JsonException or IOException or UnauthorizedAccessException)
        {
            return new() { Status = AgentRunReadStatus.Unreadable, ReadAt = readAt, Detail = exception.GetType().Name };
        }
    }

    private static AgentRunState? CaptureState(string root, Guid runId, out string? runDirectory)
    {
        var directory = AgentRunStore.ResolveRunDirectory(root, runId);
        runDirectory = AgentRunStore.GetAttributes(directory) is null ? null : directory;
        // Why: A second state read could see a catalog extension committed in between, mixing two commits.
        return runDirectory is null ? null : AgentRunStore.ReadCommittedState(runDirectory, runId, verifyReferences: false);
    }

    private (IReadOnlyDictionary<Guid, string>? Names, string? Detail) ReadNames(AgentRunState state, string runDirectory)
    {
        try
        {
            var catalog = AgentRunCardCatalog.Merge(state, hash => ReadCatalogBlob(runDirectory, hash));
            return catalog is null
                ? (null, "catalog extension invalid")
                : (catalog.ToDictionary(entry => entry.Key, entry => entry.Value?.Name ?? throw new JsonException()), null);
        }
        catch (Exception exception) when (exception is AgentRunStore.StoreException or JsonException or IOException or UnauthorizedAccessException or ArgumentNullException)
        {
            return (null, exception.GetType().Name);
        }
    }

    private JsonElement ReadCatalogBlob(string runDirectory, string hash)
    {
        var bytes = AgentRunStore.ReadVerifiedBlob(AgentRunStore.BlobPath(runDirectory, hash), hash)
            ?? throw new AgentRunStore.StoreException(AgentErrorCode.StateCorrupt);
        var blob = _catalogBlobs.GetOrAdd(hash, _ =>
        {
            using var document = JsonDocument.Parse(bytes);
            var element = document.RootElement;
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty("kind", out var kind)
                && kind.ValueKind == JsonValueKind.String && kind.GetString() == AgentRunCardCatalog.BlobKind
                ? element.Clone()
                : default;
        });

        if (_catalogBlobs.Count > CatalogCacheLimit)
        {
            _catalogBlobs.Clear();
        }

        return blob;
    }

    private string? ReadSummary(string root, string folderName, List<AgentRunSummary> runs)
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
            var state = CaptureState(root, id, out var runDirectory);
            if (state is null)
            {
                return "state.json missing";
            }

            var readAt = _timeProvider.GetUtcNow();
            var names = ReadNames(state, runDirectory!).Names;
            var commanderNames = names is not null && state.RunSpec.Commanders is { Count: > 0 } commanders
                ? commanders.OrderBy(commander => commander.Slot)
                    .Where(commander => names.ContainsKey(commander.CardId))
                    .Select(commander => names[commander.CardId])
                    .ToArray()
                : null;

            runs.Add(new AgentRunSummary
            {
                RunId = state.RunId,
                Mode = state.RunSpec.Mode,
                Pool = state.RunSpec.Pool.Mode,
                State = AgentRunBudgetRule.GetRunState(state, readAt),
                CommanderNames = commanderNames,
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
