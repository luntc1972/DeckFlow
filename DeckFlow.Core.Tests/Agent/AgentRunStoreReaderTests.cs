using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises listing committed agent runs without writing to the store.</summary>
public sealed class AgentRunStoreReaderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid RunId = new("abcdef01-2345-6789-abcd-ef0123456789");
    private static readonly Guid OtherRunId = new("bbcdef01-2345-6789-abcd-ef0123456789");

    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly FixedClock _clock = new();
    private readonly Probe _probe = new(AgentRunRootVolume.LocalLinux);

    private string RunsDirectory => Path.Combine(_root, "agent-runs");
    private string RunDirectory => Path.Combine(RunsDirectory, RunId.ToString("D"));

    /// <summary>Matches the store's committed state to the reader's summary.</summary>
    [Fact]
    public void ListRuns_StoreWrittenRun_ReturnsSummary()
    {
        var store = CreateAuthorizedRun();
        var opened = store.Open(RunId.ToString("D"));
        Assert.Null(opened.Error);
        var state = Assert.IsType<AgentRunState>(opened.Value);

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Empty(listing.Skipped);
        var summary = Assert.Single(listing.Runs);
        Assert.Equal(state.RunId, summary.RunId);
        Assert.Equal(state.RunSpec.Mode, summary.Mode);
        Assert.Equal(state.RunSpec.Pool.Mode, summary.Pool);
        Assert.Equal(AgentWorkbenchRunState.Active, summary.State);
        Assert.Equal(state.CurrentRevisionId, summary.CurrentRevisionId);
        Assert.Equal(state.UpdatedAt, summary.LastActivity);
        Assert.Null(summary.DisplayName);
        Assert.Null(summary.CommanderNames);
    }

    /// <summary>Uses the reader's clock to report a run past its sealed deadline.</summary>
    [Fact]
    public void ListRuns_DeadlinePassed_ReportsDeadlineExpired()
    {
        CreateAuthorizedRun();
        _clock.UtcNow = Now.AddMinutes(6);

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Equal(AgentWorkbenchRunState.DeadlineExpired, Assert.Single(listing.Runs).State);
    }

    /// <summary>Returns an empty listing without creating the runs directory.</summary>
    [Fact]
    public void ListRuns_MissingRunsDirectory_ReturnsEmptyOk()
    {
        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Empty(listing.Runs);
        Assert.Empty(listing.Skipped);
        Assert.False(Directory.Exists(RunsDirectory));
    }

    /// <summary>Reports an absent state file and an unrelated folder in ordinal name order.</summary>
    [Fact]
    public void ListRuns_NonRunFolders_AreSkippedWithReasons()
    {
        CreatePrivateDirectory(RunsDirectory);
        CreatePrivateDirectory(RunDirectory);
        Directory.CreateDirectory(Path.Combine(RunsDirectory, "notes"));

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Empty(listing.Runs);
        Assert.Collection(listing.Skipped,
            skip => Assert.Equal(new AgentRunFolderSkip { FolderName = RunId.ToString("D"), Reason = "state.json missing" }, skip),
            skip => Assert.Equal(new AgentRunFolderSkip { FolderName = "notes", Reason = "not a run folder name" }, skip));
    }

    /// <summary>Skips an invalid UTF-8 hash while listing the healthy run.</summary>
    [Fact]
    public void ListRuns_StateWithInvalidUtf8_SkipsFolderAndListsOthers()
    {
        CreateAuthorizedRun();
        CreateAuthorizedRun(OtherRunId);
        var statePath = Path.Combine(RunDirectory, "state.json");
        var bytes = File.ReadAllBytes(statePath);
        var hashPrefix = "\"sha256\":\""u8;
        var hashStart = bytes.AsSpan().IndexOf(hashPrefix);
        Assert.True(hashStart >= 0);
        bytes[hashStart + hashPrefix.Length] = 0xFF;
        File.WriteAllBytes(statePath, bytes);

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Equal(OtherRunId, Assert.Single(listing.Runs).RunId);
        var skipped = Assert.Single(listing.Skipped);
        Assert.Equal(RunId.ToString("D"), skipped.FolderName);
        Assert.Equal(nameof(InvalidOperationException), skipped.Reason);
    }

    /// <summary>Skips a null pool even when the state's hash matches.</summary>
    [Fact]
    public void ListRuns_ValidHashWithNullPool_SkipsFolderAndListsOthers()
    {
        CreateAuthorizedRun();
        CreateAuthorizedRun(OtherRunId);
        var statePath = Path.Combine(RunDirectory, "state.json");
        var envelope = JsonNode.Parse(File.ReadAllBytes(statePath))!;
        envelope["payload"]!["runSpec"]!["pool"] = null;
        var payload = JsonSerializer.SerializeToElement(envelope["payload"]);
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        File.WriteAllText(statePath, envelope.ToJsonString());

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Equal(OtherRunId, Assert.Single(listing.Runs).RunId);
        var skipped = Assert.Single(listing.Skipped);
        Assert.Equal(RunId.ToString("D"), skipped.FolderName);
        Assert.False(string.IsNullOrEmpty(skipped.Reason));
    }

    /// <summary>Lists the most recently updated run first, regardless of folder order.</summary>
    [Fact]
    public void ListRuns_MultipleRuns_OrdersByLastActivityDescending()
    {
        CreateAuthorizedRun();
        _clock.UtcNow = Now.AddMinutes(1);
        CreateAuthorizedRun(OtherRunId);

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Collection(listing.Runs,
            run => Assert.Equal(OtherRunId, run.RunId),
            run => Assert.Equal(RunId, run.RunId));
    }

    /// <summary>Rejects a root on a network volume.</summary>
    [Fact]
    public void ListRuns_RejectedVolume_ReturnsRunRootRejected()
    {
        var probe = new Probe(AgentRunRootVolume.Network);
        var reader = new AgentRunStoreReader(_root, probe, _clock);

        Assert.Equal(AgentRunReadStatus.RunRootRejected, reader.ListRuns().Status);
        Assert.Equal(1, probe.Calls);
    }

    /// <summary>Rejects a relative root before invoking the volume probe.</summary>
    [Fact]
    public void ListRuns_RelativeRoot_ReturnsRunRootRejected()
    {
        var reader = new AgentRunStoreReader("relative-root", _probe, _clock);

        Assert.Equal(AgentRunReadStatus.RunRootRejected, reader.ListRuns().Status);
        Assert.Equal(0, _probe.Calls);
    }

    /// <summary>Rejects a root reached through a directory symbolic link.</summary>
    [Fact]
    public void ListRuns_ReparsePointInRoot_ReturnsRunRootRejected()
    {
        var target = Directory.CreateDirectory(Path.Combine(_root, "target"));
        Directory.CreateDirectory(Path.Combine(target.FullName, "child"));
        var linkPath = Path.Combine(_root, "link");
        CreateSymbolicLinkOrSkip(linkPath, target.FullName);
        var reader = new AgentRunStoreReader(Path.Combine(linkPath, "child"), _probe, _clock);

        Assert.Equal(AgentRunReadStatus.RunRootRejected, reader.ListRuns().Status);
    }

    /// <summary>Reports when a regular file occupies the runs directory path.</summary>
    [Fact]
    public void ListRuns_RunsPathIsAFile_ReturnsUnreadable()
    {
        File.WriteAllText(RunsDirectory, "file");

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Unreadable, listing.Status);
        Assert.Empty(listing.Runs);
        Assert.Empty(listing.Skipped);
    }

    /// <summary>Skips an uppercase GUID folder with no canonical sibling.</summary>
    [Fact]
    public void ListRuns_NonCanonicalGuidFolderName_IsSkipped()
    {
        var folderName = RunId.ToString("D").ToUpperInvariant();
        CreatePrivateDirectory(RunsDirectory);
        Directory.CreateDirectory(Path.Combine(RunsDirectory, folderName));

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Empty(listing.Runs);
        Assert.Equal(
            new AgentRunFolderSkip { FolderName = folderName, Reason = "not a canonical run folder name" },
            Assert.Single(listing.Skipped));
    }

    /// <summary>Lists each run once even when its directory name has a case variant.</summary>
    [Fact]
    public void ListRuns_CaseVariantOfRunFolder_ListsRunOnce()
    {
        CreateAuthorizedRun();
        Directory.CreateDirectory(Path.Combine(RunsDirectory, RunId.ToString("D").ToUpperInvariant()));

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Equal(RunId, Assert.Single(listing.Runs).RunId);
    }

    /// <summary>Preserves the file snapshot across repeated reads, including an interrupted write.</summary>
    [Fact]
    public void ListRuns_LeavesRunDirectoryUnchanged()
    {
        CreateAuthorizedRun();
        var lockPath = Path.Combine(RunDirectory, "run.lock");
        File.Delete(lockPath);
        File.WriteAllText(Path.Combine(RunDirectory, $"state.json.tmp-{Guid.NewGuid():D}"), "interrupted");
        var before = SnapshotFiles();
        var reader = CreateReader();

        Assert.Equal(RunId, Assert.Single(reader.ListRuns().Runs).RunId);
        Assert.Equal(RunId, Assert.Single(reader.ListRuns().Runs).RunId);

        Assert.False(File.Exists(lockPath));
        Assert.Equal(before, SnapshotFiles());
    }

    /// <summary>Reads the committed state while another handle holds the run lock exclusively.</summary>
    [Fact]
    public void ListRuns_RunLockHeldExclusively_StillReads()
    {
        CreateAuthorizedRun();
        using var runLock = new FileStream(Path.Combine(RunDirectory, "run.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Equal(RunId, Assert.Single(listing.Runs).RunId);
    }

    /// <summary>Removes the isolated test directory.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private AgentRunStoreReader CreateReader() => new(_root, _probe, _clock);

    private AgentRunStore CreateAuthorizedRun(Guid? runId = null)
    {
        var id = runId ?? RunId;
        var store = new AgentRunStore(_root, _probe, _clock, retryCount: 0, retryDelay: TimeSpan.Zero);
        var initial = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = Guid.NewGuid().ToString("D"),
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = Now,
        };
        var spec = new AgentRunSpec
        {
            RunId = id,
            InitialDeckHash = initial.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = id,
                InputHash = initial.DeckHash,
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = 1, Proposals = 1, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(5) },
                    StartedAt = Now,
                    Deadline = Now.AddMinutes(5),
                },
            },
        };
        Assert.Null(store.Create(spec, initial).Error);
        return store;
    }

    private (string Path, long Length, DateTime LastWriteTimeUtc)[] SnapshotFiles() =>
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new FileInfo(path))
            .Select(file => (file.FullName, file.Length, file.LastWriteTimeUtc))
            .ToArray();

    private static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void CreateSymbolicLinkOrSkip(string linkPath, string targetPath)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            throw Xunit.Sdk.SkipException.ForSkip("This operating system cannot create directory symbolic links for the run-root test.");
        }
    }

    private sealed class Probe(AgentRunRootVolume volume) : IAgentRunRootProbe
    {
        public int Calls { get; private set; }

        public AgentRunRootVolume GetVolume(string fullPath)
        {
            Calls++;
            return volume;
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
