using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises run-root rejection, first commit, and interrupted-write recovery.</summary>
public sealed class AgentRunStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 16, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("D"));

    /// <summary>Rejects paths and noncanonical run identifiers.</summary>
    [Theory]
    [InlineData("..")]
    [InlineData("../86dfee5e-4ab5-4893-9004-bfa6f9660e12")]
    [InlineData(@"..\86dfee5e-4ab5-4893-9004-bfa6f9660e12")]
    [InlineData("/86dfee5e-4ab5-4893-9004-bfa6f9660e12")]
    [InlineData(@"C:\86dfee5e-4ab5-4893-9004-bfa6f9660e12")]
    [InlineData("86dfee5e4ab548939004bfa6f9660e12")]
    [InlineData(" 86dfee5e-4ab5-4893-9004-bfa6f9660e12 ")]
    public void Open_Traversal_Rejects(string runId)
    {
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));

        Assert.Equal(AgentErrorCode.PathTraversal, store.Open(runId).Error);
        Assert.False(Directory.Exists(_root));
    }

    /// <summary>Rejects UNC, WSL, and relative roots before asking the volume probe.</summary>
    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData("//server/share")]
    [InlineData(@"\\?\uNc\server\share")]
    [InlineData(@"\\WsL$\Ubuntu\home")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home")]
    [InlineData("relative/data")]
    public void Open_UncOrWslRoot_Rejects(string root)
    {
        var probe = new Probe(AgentRunRootVolume.LocalFixedNtfs);
        var store = new AgentRunStore(root, probe, new FixedClock());

        Assert.Equal(AgentErrorCode.RunRootRejected, store.Open(Guid.NewGuid().ToString("D")).Error);
        Assert.Null(probe.LastPath);
    }

    /// <summary>Requires a known local fixed NTFS volume.</summary>
    [Theory]
    [InlineData(AgentRunRootVolume.NonNtfs)]
    [InlineData(AgentRunRootVolume.Network)]
    [InlineData(AgentRunRootVolume.Unknown)]
    public void Open_NonNtfsOrMappedNetworkRoot_Rejects(AgentRunRootVolume volume)
    {
        var probe = new Probe(volume);
        var store = CreateStore(probe);

        Assert.Equal(AgentErrorCode.RunRootRejected, store.Open(Guid.NewGuid().ToString("D")).Error);
        Assert.Equal(Path.GetFullPath(_root), probe.LastPath);
        Assert.False(Directory.Exists(_root));
    }

    /// <summary>Creates the first committed state and persists canonical blob content.</summary>
    [Fact]
    public void Save_FirstWrite_CreatesState()
    {
        Directory.CreateDirectory(_root);
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var state = CreateState();
        var runId = state.RunId.ToString("D");
        var runDirectory = Path.Combine(_root, "agent-runs", runId);
        using var blob = JsonDocument.Parse("""{"z":1,"a":2}""");

        Assert.Equal(AgentErrorCode.StateMissing, store.Open(runId).Error);
        Directory.CreateDirectory(runDirectory);
        var abandonedFirstWrite = Path.Combine(runDirectory, "state.json.tmp-" + Guid.NewGuid().ToString("D"));
        File.WriteAllText(abandonedFirstWrite, "{");
        Assert.Equal(AgentErrorCode.StateMissing, store.Open(runId).Error);
        Assert.False(File.Exists(abandonedFirstWrite));

        var saved = store.Save(state, [blob.RootElement]);
        Assert.Null(saved.Error);
        Assert.True(File.Exists(Path.Combine(runDirectory, "state.json")));
        Assert.True(File.Exists(Path.Combine(runDirectory, "run.lock")));

        var reopened = store.Open(runId);
        Assert.Null(reopened.Error);
        var committed = Assert.IsType<AgentRunState>(reopened.Value);
        Assert.Equal(state.RunSpec.InitialDeckHash, committed.RunSpec.InitialDeckHash);
        Assert.Equal(state.CurrentRevisionId, committed.CurrentRevisionId);
        Assert.Equal(Now, committed.UpdatedAt);

        var blobHash = Assert.Single(committed.BlobHashes);
        var blobPath = Path.Combine(runDirectory, "blobs", blobHash + ".json");
        Assert.Equal("""{"a":2,"z":1}""", File.ReadAllText(blobPath));
        var loadedBlob = store.ReadBlob(runId, blobHash);
        Assert.Null(loadedBlob.Error);
        Assert.Equal(2, loadedBlob.Value.GetProperty("a").GetInt32());

        File.SetLastWriteTimeUtc(blobPath, Now.UtcDateTime.AddDays(-1));
        var originalWriteTime = File.GetLastWriteTimeUtc(blobPath);
        using var equivalentBlob = JsonDocument.Parse("""{"a":2,"z":1}""");
        var resaved = store.Save(committed, [equivalentBlob.RootElement]);
        Assert.Null(resaved.Error);
        Assert.Equal(blobHash, Assert.Single(Assert.IsType<AgentRunState>(resaved.Value).BlobHashes));
        Assert.Equal(originalWriteTime, File.GetLastWriteTimeUtc(blobPath));

        File.WriteAllText(blobPath, "{}");
        Assert.Equal(AgentErrorCode.StateCorrupt, store.ReadBlob(runId, blobHash).Error);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.Open(runId).Error);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.Save(committed, [blob.RootElement]).Error);
        Assert.Equal("{}", File.ReadAllText(blobPath));
    }

    /// <summary>Recovers the committed state and preserves a corrupted state for diagnosis.</summary>
    [Fact]
    public void Save_InterruptedWrite_RecoversCommittedState()
    {
        Directory.CreateDirectory(_root);
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var state = CreateState();
        var runId = state.RunId.ToString("D");
        Assert.Null(store.Save(state).Error);
        state = state with { CurrentRevisionId = Guid.NewGuid() };
        Assert.Null(store.Save(state).Error);

        var statePath = Path.Combine(_root, "agent-runs", runId, "state.json");
        var tempPath = statePath + ".tmp-" + Guid.NewGuid().ToString("D");
        File.WriteAllText(tempPath, """{"payload":""");
        var lockPath = Path.Combine(_root, "agent-runs", runId, "run.lock");
        using (var processLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(AgentErrorCode.RunLocked, store.Open(runId).Error);
            Assert.Equal(AgentErrorCode.RunLocked, store.Save(state).Error);
            Assert.True(File.Exists(tempPath));
        }

        var recovered = store.Open(runId);
        Assert.Null(recovered.Error);
        Assert.Equal(state.CurrentRevisionId, recovered.Value?.CurrentRevisionId);
        Assert.False(File.Exists(tempPath));

        var original = File.ReadAllText(statePath);
        var edited = original.Replace(state.CurrentRevisionId.ToString("D"), Guid.NewGuid().ToString("D"), StringComparison.Ordinal);
        Assert.NotEqual(original, edited);
        File.WriteAllText(statePath, edited);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.Open(runId).Error);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.Save(state).Error);
        Assert.Equal(edited, File.ReadAllText(statePath));
    }

    /// <summary>Removes the isolated test directory.</summary>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private AgentRunStore CreateStore(Probe probe) =>
        new(_root, probe, new FixedClock(), retryCount: 0, retryDelay: TimeSpan.Zero);

    private static AgentRunState CreateState()
    {
        var runId = Guid.NewGuid();
        return new AgentRunState
        {
            RunId = runId,
            RunSpec = new AgentRunSpec { RunId = runId, InitialDeckHash = "initial-deck" },
            CurrentRevisionId = Guid.NewGuid(),
        };
    }

    private sealed class Probe(AgentRunRootVolume volume) : IAgentRunRootProbe
    {
        public string? LastPath { get; private set; }

        public AgentRunRootVolume GetVolume(string fullPath)
        {
            LastPath = fullPath;
            return volume;
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
