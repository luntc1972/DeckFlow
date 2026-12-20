using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentRunStoreTests
{
    private const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateDirectoryMode = PrivateFileMode | UnixFileMode.UserExecute;
    private const UnixFileMode GroupOrOtherMode =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>Creates directories, state, lock, and blob with private modes and preserves the state mode on replacement.</summary>
    [LinuxFact]
    public void Save_PermissiveUmask_CreatesPrivateRunArtifacts()
    {
        AssertPermissiveUmask();
        var clock = new FixedClock();
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalLinux), clock);
        var state = CreateState();
        var runsDirectory = Path.Combine(_root, "agent-runs");
        var runDirectory = Path.Combine(runsDirectory, state.RunId.ToString("D"));
        var blobDirectory = Path.Combine(runDirectory, "blobs");
        var statePath = Path.Combine(runDirectory, "state.json");
        using var blob = JsonDocument.Parse("""{"value":1}""");

        var saved = store.Save(state, [blob.RootElement]);
        Assert.Null(saved.Error);
        Assert.Equal(PrivateDirectoryMode, GetUnixMode(runsDirectory));
        Assert.Equal(PrivateDirectoryMode, GetUnixMode(runDirectory));
        Assert.Equal(PrivateDirectoryMode, GetUnixMode(blobDirectory));
        Assert.Equal(PrivateFileMode, GetUnixMode(statePath));
        Assert.Equal(PrivateFileMode, GetUnixMode(Path.Combine(runDirectory, "run.lock")));
        Assert.Equal(PrivateFileMode, GetUnixMode(Assert.Single(Directory.EnumerateFiles(blobDirectory))));
        Assert.Empty(Directory.EnumerateFiles(runDirectory, "*.tmp-*", SearchOption.AllDirectories));

        clock.UtcNow = Now.AddMinutes(1);
        Assert.Null(store.Save(Assert.IsType<AgentRunState>(saved.Value)).Error);
        Assert.Equal(PrivateFileMode, GetUnixMode(statePath));
        Assert.Empty(Directory.EnumerateFiles(runDirectory, "*.tmp-*", SearchOption.AllDirectories));
        var reloaded = store.Open(state.RunId.ToString("D"));
        Assert.Equal(clock.UtcNow, Assert.IsType<AgentRunState>(reloaded.Value).UpdatedAt);
    }

    /// <summary>Creates the pinned goal facts lock and snapshot with private modes, including snapshot replacement.</summary>
    [LinuxFact]
    public async Task WithPinnedGoalFactsAsync_PermissiveUmask_CreatesPrivateSnapshotAndLock()
    {
        AssertPermissiveUmask();
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalLinux));
        var state = CreateState();
        Assert.Null(store.Save(state).Error);
        var runId = state.RunId.ToString("D");
        var runDirectory = Path.Combine(_root, "agent-runs", runId);
        var snapshotPath = Path.Combine(runDirectory, "agent-goal-facts-v1.json");
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        var created = await store.WithPinnedGoalFactsAsync(runId, facts =>
            Task.FromResult(facts.TryPinCastability(firstId, new AgentCardFacts { CardId = firstId, Name = "First" })));
        Assert.True(created.Result);
        Assert.Equal(PrivateFileMode, GetUnixMode(snapshotPath));
        Assert.Equal(PrivateFileMode, GetUnixMode(Path.Combine(runDirectory, "agent-goal-facts-v1.lock")));
        Assert.Empty(Directory.EnumerateFiles(runDirectory, "*.tmp-*", SearchOption.AllDirectories));

        var updated = await store.WithPinnedGoalFactsAsync(runId, facts =>
            Task.FromResult(facts.TryPinCastability(secondId, new AgentCardFacts { CardId = secondId, Name = "Second" })));
        Assert.True(updated.Result);
        Assert.Contains(firstId, updated.Facts.Castability.Keys);
        Assert.Contains(secondId, updated.Facts.Castability.Keys);
        Assert.Equal(PrivateFileMode, GetUnixMode(snapshotPath));
        Assert.Empty(Directory.EnumerateFiles(runDirectory, "*.tmp-*", SearchOption.AllDirectories));
    }

    /// <summary>Rejects an existing agent-runs directory with group or other permissions.</summary>
    [LinuxFact]
    public void Save_UnsafeAgentRunsDirectory_RejectsWithoutChangingDirectory() =>
        AssertUnsafeDirectoryRejected(CreateState(), "agent-runs");

    /// <summary>Rejects an existing run directory with group or other permissions.</summary>
    [LinuxFact]
    public void Save_UnsafeRunDirectory_RejectsWithoutChangingDirectory()
    {
        var state = CreateState();
        AssertUnsafeDirectoryRejected(state, "agent-runs", state.RunId.ToString("D"));
    }

    /// <summary>Rejects an existing blobs directory with group or other permissions.</summary>
    [LinuxFact]
    public void Save_UnsafeBlobDirectory_RejectsWithoutChangingDirectory()
    {
        var state = CreateState();
        AssertUnsafeDirectoryRejected(state, "agent-runs", state.RunId.ToString("D"), "blobs");
    }

    private void AssertUnsafeDirectoryRejected(AgentRunState state, params string[] components)
    {
        AssertPermissiveUmask();
        var parent = _root;
        foreach (var component in components[..^1])
        {
            parent = AgentStoreTestDirectories.Create(Path.Combine(parent, component)).FullName;
        }

        var unsafePath = Directory.CreateDirectory(Path.Combine(parent, components[^1])).FullName;
        var originalMode = GetUnixMode(unsafePath);
        Assert.NotEqual(0, (int)(originalMode & GroupOrOtherMode));

        var store = CreateStore(new Probe(AgentRunRootVolume.LocalLinux));
        Assert.Equal(AgentErrorCode.RunRootRejected, store.Save(state).Error);
        Assert.Equal(AgentErrorCode.RunRootRejected, store.Open(state.RunId.ToString("D")).Error);
        Assert.Equal(originalMode, GetUnixMode(unsafePath));
        Assert.Empty(Directory.EnumerateFileSystemEntries(unsafePath));
    }

    private void AssertPermissiveUmask()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "umask-check");
        File.WriteAllText(path, "");
        Assert.True((GetUnixMode(path) & GroupOrOtherMode) != 0,
            "The host umask must allow a group or other bit on a file created with the default mode.");
    }

    private static UnixFileMode GetUnixMode(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        return File.GetUnixFileMode(path);
    }
}
