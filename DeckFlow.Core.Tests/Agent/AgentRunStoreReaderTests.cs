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

    /// <summary>Reports empty and unknown run IDs as absent.</summary>
    [Fact]
    public void ReadRun_UnknownRun_ReturnsNotFound()
    {
        CreateAuthorizedRun();
        var reader = CreateReader();

        Assert.Equal(AgentRunReadStatus.NotFound, reader.ReadRun(Guid.Empty).Status);
        Assert.Equal(AgentRunReadStatus.NotFound, reader.ReadRun(OtherRunId).Status);
    }

    /// <summary>Reads the same committed state as the store and reports the reader's time.</summary>
    [Fact]
    public void ReadRun_StoreWrittenRun_MatchesStoreOpen()
    {
        var store = CreateAuthorizedRun();
        var opened = store.Open(RunId.ToString("D"));
        Assert.Null(opened.Error);
        var expected = Assert.IsType<AgentRunState>(opened.Value);
        _clock.UtcNow = Now.AddSeconds(1);

        var read = CreateReader().ReadRun(RunId);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        AgentReadAssert.SameCanonicalJson(expected, Assert.IsType<AgentRunState>(read.Value));
        Assert.Equal(_clock.UtcNow, read.ReadAt);
    }

    /// <summary>Reads every name from the store-written card catalog.</summary>
    [Fact]
    public void ReadCardNames_StoreWrittenRunWithCatalog_ReturnsNames()
    {
        var cards = new Dictionary<Guid, AgentRunCatalogCard>
        {
            [RunId] = new() { Name = "First card", NameVerified = true },
            [OtherRunId] = new() { Name = "Second card", NameVerified = false },
        };
        CreateAuthorizedRun(blobs: [CatalogBlob(cards)]);

        var read = CreateReader().ReadCardNames(RunId);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        var names = Assert.IsAssignableFrom<IReadOnlyDictionary<Guid, string>>(read.Value);
        Assert.Equal(cards.Count, names.Count);
        Assert.Equal("First card", names[RunId]);
        Assert.Equal("Second card", names[OtherRunId]);
    }

    /// <summary>Lists commander names in slot order.</summary>
    [Fact]
    public void ListRuns_RunWithCatalog_FillsCommanderNamesInSlotOrder()
    {
        var cards = new Dictionary<Guid, AgentRunCatalogCard>
        {
            [RunId] = new() { Name = "First commander" },
            [OtherRunId] = new() { Name = "Second commander" },
        };
        CreateAuthorizedRun(commanders:
        [
            new() { CardId = OtherRunId, Slot = 2 },
            new() { CardId = RunId, Slot = 1 },
        ], blobs: [CatalogBlob(cards)]);

        var listing = CreateReader().ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Equal(new[] { "First commander", "Second commander" }, Assert.Single(listing.Runs).CommanderNames);
    }

    /// <summary>Keeps a run with a null commander listed when its catalog can be read.</summary>
    [Fact]
    public void ListRuns_NullCommanderEntry_ListsRunWithoutCommanderNames()
    {
        var blob = CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [RunId] = new() { Name = "Commander" } });
        CreateAuthorizedRun(commanders: [new() { CardId = RunId, Slot = 1 }], blobs: [blob]);
        var path = Path.Combine(RunDirectory, "state.json");
        var envelope = JsonNode.Parse(File.ReadAllBytes(path))!;
        var payload = envelope["payload"]!;
        payload["runSpec"]!["commanders"]!.AsArray()[0] = null;
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
        File.WriteAllText(path, envelope.ToJsonString());
        var reader = CreateReader();
        Assert.Equal(AgentRunReadStatus.Ok, reader.ReadCardNames(RunId).Status);

        var listing = reader.ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Empty(listing.Skipped);
        Assert.Null(Assert.Single(listing.Runs).CommanderNames);
    }

    /// <summary>Reports invalid catalog content even when its blob hash matches.</summary>
    [Fact]
    public void ReadCardNames_CorruptCatalogContent_ReturnsUnreadable()
    {
        var blob = JsonSerializer.SerializeToElement(new { kind = AgentRunCardCatalog.BlobKind, cards = (object?)null });
        CreateAuthorizedRun(blobs: [blob]);

        var read = CreateReader().ReadCardNames(RunId);

        Assert.Equal(AgentRunReadStatus.Unreadable, read.Status);
        Assert.Null(read.Value);
    }

    /// <summary>Keeps the run listed when its catalog blob cannot be read.</summary>
    [Fact]
    public void ListRuns_RunWithMissingCatalog_LeavesCommanderNamesNull()
    {
        var blob = CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [RunId] = new() { Name = "Commander" } });
        CreateAuthorizedRun(commanders: [new() { CardId = RunId, Slot = 1 }], blobs: [blob]);
        var reader = CreateReader();
        Assert.Equal(AgentRunReadStatus.Ok, reader.ReadCardNames(RunId).Status);
        var hash = AgentHash.Sha256(AgentRunStore.Canonicalize(blob));
        File.Delete(AgentRunStore.BlobPath(RunDirectory, hash));

        reader = CreateReader();
        var listing = reader.ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Null(Assert.Single(listing.Runs).CommanderNames);
        Assert.Equal(AgentRunReadStatus.Unreadable, reader.ReadCardNames(RunId).Status);
    }

    /// <summary>Reuses a verified catalog after the file is deleted.</summary>
    [Fact]
    public void ReadCardNames_CachedCatalogBlobDeleted_ReturnsNames()
    {
        var blob = CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [RunId] = new() { Name = "Commander" } });
        CreateAuthorizedRun(blobs: [blob]);
        var reader = CreateReader();
        var initial = reader.ReadCardNames(RunId);
        Assert.Equal(AgentRunReadStatus.Ok, initial.Status);
        File.Delete(AgentRunStore.BlobPath(RunDirectory, AgentHash.Sha256(AgentRunStore.Canonicalize(blob))));

        var cached = reader.ReadCardNames(RunId);

        Assert.Equal(AgentRunReadStatus.Ok, cached.Status);
        AgentReadAssert.SameCanonicalJson(initial.Value, cached.Value);
    }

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
        Assert.Equal((DateTimeOffset?)Now, summary.StartedAt);
        Assert.Null(summary.DisplayName);
        Assert.Null(summary.CommanderNames);
    }

    [Fact]
    public void ListRuns_StoredSealHasNoStart_LeavesStartedAtNull()
    {
        CreateAuthorizedRun();
        var statePath = Path.Combine(RunDirectory, "state.json");
        var envelope = JsonNode.Parse(File.ReadAllBytes(statePath))!;
        var payload = envelope["payload"]!;
        payload["runSpec"]!["authorization"]!["budget"]!.AsObject().Remove("startedAt");
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
        File.WriteAllText(statePath, envelope.ToJsonString());

        Assert.Null(Assert.Single(CreateReader().ListRuns().Runs).StartedAt);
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

    /// <summary>Retries two sharing violations before successfully reading the committed state.</summary>
    [Fact]
    public void ReadRun_TwoTransientSharingViolations_ReturnsOkAfterThreeAttempts()
    {
        CreateAuthorizedRun();
        var attempts = 0;
        var reader = CreateReader(path => ++attempts <= 2
            ? throw new IOException("Sharing violation.", unchecked((int)0x80070020))
            : AgentRunStore.ReadSharedBytes(path));

        Assert.Equal(AgentRunReadStatus.Ok, reader.ReadRun(RunId).Status);
        Assert.Equal(3, attempts);
    }

    /// <summary>Reports the failure type and timestamp after exhausting the default retry budget.</summary>
    [Fact]
    public void ReadRun_PersistentFailure_ReturnsUnreadableAfterFiveAttempts()
    {
        CreateAuthorizedRun();
        var attempts = 0;
        var reader = CreateReader(_ =>
        {
            attempts++;
            throw new IOException("Sharing violation.", unchecked((int)0x80070020));
        });

        var read = reader.ReadRun(RunId);

        Assert.Equal(AgentRunReadStatus.Unreadable, read.Status);
        Assert.Equal(Now, read.ReadAt);
        Assert.Equal(nameof(IOException), read.Detail);
        Assert.Equal(5, attempts);
    }

    /// <summary>Retries corrupt content exceptions before reporting an unreadable run.</summary>
    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NullReferenceException))]
    public void ReadRun_CorruptContentException_ReturnsUnreadableAfterFiveAttempts(Type exceptionType)
    {
        CreateAuthorizedRun();
        var attempts = 0;
        var reader = CreateReader(_ =>
        {
            attempts++;
            throw (Exception)Activator.CreateInstance(exceptionType)!;
        });

        var read = reader.ReadRun(RunId);

        Assert.Equal(AgentRunReadStatus.Unreadable, read.Status);
        Assert.Equal(exceptionType.Name, read.Detail);
        Assert.Equal(5, attempts);
    }

    /// <summary>Checks the directory once without attempting to open a state file for an absent run.</summary>
    [Fact]
    public void ReadRun_MissingRunDirectory_ReturnsNotFoundAfterOneAttempt()
    {
        CreateAuthorizedRun(OtherRunId);
        var attempts = 0;
        var rootChecks = _probe.Calls;
        var reader = CreateReader(path =>
        {
            attempts++;
            return AgentRunStore.ReadSharedBytes(path);
        });

        Assert.Equal(AgentRunReadStatus.NotFound, reader.ReadRun(RunId).Status);
        Assert.Equal(rootChecks + 1, _probe.Calls);
        Assert.Equal(0, attempts);
    }

    /// <summary>Reports a newer state schema and gives a format-specific reason when listing runs.</summary>
    [Fact]
    public void ReadRun_SchemaVersionThree_ReturnsUnsupportedFormat()
    {
        WriteNewerSchema(runSpec: false, version: 3);
        var attempts = 0;
        var reader = CreateReader(path =>
        {
            attempts++;
            return AgentRunStore.ReadSharedBytes(path);
        });

        Assert.Equal(AgentRunReadStatus.UnsupportedFormat, reader.ReadRun(RunId).Status);
        Assert.Equal(1, attempts);

        var listing = reader.ListRuns();
        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Empty(listing.Runs);
        Assert.Contains("different DeckFlow build wrote", Assert.Single(listing.Skipped).Reason);
        Assert.Equal(2, attempts);
    }

    /// <summary>Reports a newer nested run-spec schema without retrying.</summary>
    [Fact]
    public void ReadRun_RunSpecSchemaVersionThree_ReturnsUnsupportedFormat()
    {
        WriteNewerSchema(runSpec: true, version: 3);
        var attempts = 0;
        var reader = CreateReader(path =>
        {
            attempts++;
            return AgentRunStore.ReadSharedBytes(path);
        });

        Assert.Equal(AgentRunReadStatus.UnsupportedFormat, reader.ReadRun(RunId).Status);
        Assert.Equal(1, attempts);
    }

    /// <summary>Round-trips a draft through initialization and the store with or without a deck name.</summary>
    [Theory]
    [InlineData("my-deck", 2)]
    [InlineData(null, 1)]
    public void ReadRun_DraftWithOptionalDeckName_RoundTripsSealedSpec(string? deckName, int expectedVersion)
    {
        var draft = DeckNameDraft(deckName);
        var json = JsonSerializer.Serialize(draft, AgentRunStore.JsonOptions);
        var loaded = Assert.IsType<AgentCommandRunSpec>(
            JsonSerializer.Deserialize<AgentCommandRunSpec>(json, AgentRunStore.JsonOptions));
        Assert.Equal(1, loaded.SchemaVersion);
        var request = loaded.ToRequest("user-budget.json");
        Assert.Equal(deckName, request.DeckName);
        var spec = SealDeckNameDraft(request);
        Assert.Equal(expectedVersion, spec.SchemaVersion);
        Assert.Equal(deckName, spec.DeckName);
        var store = new AgentRunStore(_root, _probe, _clock, retryCount: 0);

        var created = store.Create(spec, InitialRevision(spec));
        Assert.Null(created.Error);
        var path = Path.Combine(RunsDirectory, spec.RunId.ToString("D"), "state.json");
        var stateText = File.ReadAllText(path);
        using var state = JsonDocument.Parse(stateText);
        var payload = state.RootElement.GetProperty("payload");
        Assert.Equal(1, payload.GetProperty("schemaVersion").GetInt32());
        var sealedSpec = payload.GetProperty("runSpec");
        Assert.Equal(expectedVersion, sealedSpec.GetProperty("schemaVersion").GetInt32());
        if (deckName is null)
        {
            Assert.DoesNotContain("\"deckName\"", stateText);
        }
        else
        {
            Assert.Equal(deckName, sealedSpec.GetProperty("deckName").GetString());
        }

        var opened = store.Open(spec.RunId.ToString("D"));
        Assert.Null(opened.Error);
        AgentReadAssert.SameCanonicalJson(spec, Assert.IsType<AgentRunState>(opened.Value).RunSpec);
        var read = CreateReader().ReadRun(spec.RunId);
        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        AgentReadAssert.SameCanonicalJson(spec, Assert.IsType<AgentRunState>(read.Value).RunSpec);
    }

    /// <summary>Refuses to create a run with an inconsistent sealed spec.</summary>
    [Theory]
    [InlineData(2, null)]
    [InlineData(1, "my-deck")]
    [InlineData(2, "My-Deck")]
    public void Create_SealedSpecWithInvalidDeckNameSchema_ReturnsInvalidRunInput(int version, string? deckName)
    {
        var spec = SealDeckNameDraft(DeckNameDraft(null).ToRequest("user-budget.json"));
        var invalid = spec with { SchemaVersion = version, DeckName = deckName };
        var store = new AgentRunStore(_root, _probe, _clock, retryCount: 0);

        var result = store.Create(invalid, InitialRevision(spec));

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Value);
        Assert.False(File.Exists(Path.Combine(RunsDirectory, spec.RunId.ToString("D"), "state.json")));
    }

    /// <summary>Reports schema and deck name disagreements as corrupt even with a valid payload hash.</summary>
    [Theory]
    [InlineData(2, null)]
    [InlineData(1, "my-deck")]
    [InlineData(2, "My-Deck")]
    public void ReadRun_SealedSpecWithInvalidDeckNameSchema_ReturnsUnreadable(int version, string? deckName)
    {
        var store = CreateAuthorizedRun();
        RewriteStatePayload(payload =>
        {
            var spec = payload["runSpec"]!;
            spec["schemaVersion"] = version;
            if (deckName is not null)
            {
                spec["deckName"] = deckName;
            }
        });

        Assert.Equal(AgentErrorCode.StateCorrupt, store.Open(RunId.ToString("D")).Error);
        Assert.Equal(AgentRunReadStatus.Unreadable, CreateReader().ReadRun(RunId).Status);
    }

    /// <summary>Verifies that reading a satisfied outcome matches the locked outcome and preserves every file.</summary>
    [Fact]
    public void ReadOutcome_FinalizedSatisfiedRun_MatchesLockedOutcomeWithoutWriting()
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(100));
        var store = new AgentRunStore(run.Root, _probe, _clock, retryCount: 0);
        Assert.Null(store.FinishRevision(run.RunId, run.Initial.RevisionId, evaluation: new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Stored finish evaluation.",
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Gates = []
        }).Error);
        var expected = Assert.IsType<AgentRunOutcome>(store.BuildOutcome(run.RunId).Value);
        var lockPath = Path.Combine(run.RunDirectory, "run.lock");
        File.Delete(lockPath);
        var before = SnapshotFiles();
        var reader = new AgentRunStoreReader(run.Root, _probe, _clock, retryCount: 0);

        var read = reader.ReadOutcome(run.RunGuid);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        var outcome = Assert.IsType<AgentRunOutcome>(read.Value);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, outcome.StoppingReason);
        Assert.Equal(expected.StoppingReason, outcome.StoppingReason);
        Assert.Equal(expected.SelectedRevisionId, outcome.SelectedRevisionId);
        Assert.Equal(expected.Uncertainties.ToArray(), outcome.Uncertainties.ToArray());
        Assert.Equal(before, SnapshotFiles());

        (string Path, DateTime LastWriteTimeUtc)[] SnapshotFiles() =>
            Directory.EnumerateFileSystemEntries(run.RunDirectory, "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal).Select(path => (path, File.GetLastWriteTimeUtc(path))).ToArray();
    }

    /// <summary>Exercises every reader member with an exclusive run lock while preserving every file.</summary>
    [Fact]
    public void ReadAll_PopulatedRunWithRunLockHeld_ReturnsOkAndLeavesFilesUnchanged()
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(101,
            AgentRunReaderFixture.Card(AgentRunReaderFixture.First),
            AgentRunReaderFixture.Card(AgentRunReaderFixture.Second)));
        var rejected = run.Preview(removes: [AgentRunReaderFixture.Card(AgentRunReaderFixture.Second)]);
        run.Reject(rejected.Id, "Keep this card.");
        var applied = run.Preview(removes: [AgentRunReaderFixture.Card(AgentRunReaderFixture.First)]);
        var current = run.Apply(applied).CurrentRevisionId;
        var store = new AgentRunStore(run.Root, _probe, _clock);
        Assert.Null(store.AppendCatalogExtension(run.RunId, current,
            CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [RunId] = new() { Name = "Extension" } })).Error);

        var tempPath = Path.Combine(run.RunDirectory, $"state.json.tmp-{Guid.NewGuid():D}");
        File.WriteAllText(tempPath, "interrupted write");
        var before = Snapshot();
        var reader = new AgentRunStoreReader(run.Root, _probe, _clock, AgentRunStore.ReadSharedBytes, retryDelay: TimeSpan.Zero);
        var id = run.RunGuid;
        using (File.Open(Path.Combine(run.RunDirectory, "run.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var listing = reader.ListRuns();
            Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
            Assert.Equal(id, Assert.Single(listing.Runs).RunId);
            AgentReadAssert.SameCanonicalJson(listing, reader.ListRuns());
            AssertRepeat(() => reader.ReadRun(id));
            AssertRepeat(() => reader.ReadCardNames(id));
            AssertRepeat(() => reader.ReadRevision(id, current));
            AssertRepeat(() => reader.ReadRevisionHistory(id));
            AssertRepeat(() => reader.ReadRevisionDetail(id, current));
            AssertRepeat(() => reader.ReadProposals(id));
            AssertRepeat(() => reader.ReadProposal(id, applied.Id));
        }

        var after = Snapshot();
        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), after.Keys.Order(StringComparer.Ordinal));
        foreach (var (path, file) in before)
        {
            Assert.Equal(file.Bytes, after[path].Bytes);
            Assert.Equal(file.LastWriteTimeUtc, after[path].LastWriteTimeUtc);
        }

        Assert.True(File.Exists(tempPath));

        Dictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)> Snapshot() =>
            Directory.EnumerateFiles(run.Root, "*", SearchOption.AllDirectories).ToDictionary(
                path => Path.GetRelativePath(run.Root, path),
                path => (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path)),
                StringComparer.Ordinal);

        static void AssertRepeat<T>(Func<AgentRunRead<T>> read) where T : class
        {
            var first = read();
            Assert.Equal(AgentRunReadStatus.Ok, first.Status);
            Assert.Equal(Now, first.ReadAt);
            AgentReadAssert.SameCanonicalJson(first, read());
        }
    }

    /// <summary>Returns the decklist and diagnostic when a catalog extension has the wrong kind.</summary>
    [Fact]
    public void ReadRevisionDetail_InvalidCatalogExtension_ReturnsDecklistWithReason()
    {
        var card = AgentRunReaderFixture.Card(AgentRunReaderFixture.First);
        var catalog = CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [card.CardId] = new() { Name = "Known" } });
        var store = CreateAuthorizedRun(blobs: [catalog], entries: [card]);
        var revisionId = Assert.IsType<AgentRunState>(store.Open(RunId.ToString("D")).Value).CurrentRevisionId;
        var reader = CreateReader();
        Assert.Null(reader.ReadRevisionDetail(RunId, revisionId).Detail);
        Assert.Null(store.AppendCatalogExtension(RunId.ToString("D"), revisionId,
            JsonSerializer.SerializeToElement(new { kind = "invalid" })).Error);

        var read = reader.ReadRevisionDetail(RunId, revisionId);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        Assert.Equal("catalog extension invalid", read.Detail);
        var entry = Assert.Single(read.Value!.Decklist);
        Assert.Equal(card.CardId, entry.CardId);
        Assert.Null(entry.Name);
        Assert.Equal(AgentRunReadStatus.Unreadable, reader.ReadCardNames(RunId).Status);
    }

    /// <summary>Keeps names and details from readable catalog parts when a duplicate card is damaged.</summary>
    [Theory]
    [InlineData("""{"name":null}""", false)]
    [InlineData("null", false)]
    [InlineData("""{"name":null}""", true)]
    public void ReadRevisionDetail_DamagedDuplicateExtensionCard_KeepsAllNamesWithoutError(string damagedCard, bool duplicateEarlierExtension)
    {
        var first = AgentRunReaderFixture.Card(AgentRunReaderFixture.First);
        var second = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var third = AgentRunReaderFixture.Card(AgentRunReaderFixture.Third);
        var initial = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard> { [first.CardId] = new() { Name = "Initial", TypeLine = "Creature" } })
        {
            CardDetails = new AgentRunCardDetails()
        };
        var store = CreateAuthorizedRun(blobs: [JsonSerializer.SerializeToElement(initial, AgentRunStore.JsonOptions)],
            entries: [first, second, third]);
        var runId = RunId.ToString("D");
        var revisionId = Assert.IsType<AgentRunState>(store.Open(runId).Value).CurrentRevisionId;
        Assert.Null(store.AppendCatalogExtension(runId, revisionId, CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard>
        {
            [second.CardId] = new() { Name = "Earlier", TypeLine = "Land" }
        })).Error);
        var duplicateCardId = duplicateEarlierExtension ? second.CardId : first.CardId;
        using var damaged = JsonDocument.Parse($$$"""
            {"kind":"{{{AgentRunCardCatalog.BlobKind}}}","cards":{
                "{{{duplicateCardId}}}":{{{damagedCard}}}
            }}
            """);
        Assert.Null(store.AppendCatalogExtension(runId, revisionId, damaged.RootElement).Error);
        Assert.Null(store.AppendCatalogExtension(runId, revisionId, CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard>
        {
            [third.CardId] = new() { Name = "Later", TypeLine = "Artifact" }
        })).Error);

        var read = CreateReader().ReadRevisionDetail(RunId, revisionId);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        Assert.Null(read.Detail);
        var rows = read.Value!.Decklist.ToDictionary(row => row.CardId);
        Assert.Equal(("Creature", "Land", "Artifact"),
            (rows[first.CardId].TypeLine, rows[second.CardId].TypeLine, rows[third.CardId].TypeLine));
        Assert.Equal(("Initial", "Earlier", "Later"),
            (rows[first.CardId].Name, rows[second.CardId].Name, rows[third.CardId].Name));
    }

    /// <summary>Reads optional fields independently and preserves the distinction between marker states.</summary>
    [Theory]
    [InlineData(",\"cardDetails\":{\"categoryDataAvailable\":true}", "\"{G}\"", "[\"Ramp\",null,\" \",\"Draw\"]", AgentCardDetailState.Available, true, true)]
    [InlineData(",\"cardDetails\":{\"categoryDataAvailable\":false}", "42", "[\"Ramp\",\"Draw\"]", AgentCardDetailState.Available, false, true)]
    [InlineData(",\"cardDetails\":{\"categoryDataAvailable\":true}", "\"{G}\"", "{}", AgentCardDetailState.Available, true, false)]
    [InlineData(",\"cardDetails\":{\"categoryDataAvailable\":true}", "\"{G}\"", "[\"Ramp\",42]", AgentCardDetailState.Available, true, false)]
    [InlineData("", "\"{G}\"", "[]", AgentCardDetailState.NotStored, false, false)]
    [InlineData(",\"cardDetails\":42", "\"{G}\"", "[]", AgentCardDetailState.Unreadable, false, false)]
    [InlineData(",\"cardDetails\":{\"categoryDataAvailable\":\"true\"}", "\"{G}\"", "[]", AgentCardDetailState.Unreadable, false, false)]
    public void ReadRevisionDetail_OptionalCatalogFieldsVary_ReturnsIndependentDetailsAndState(
        string marker, string manaCost, string roles, AgentCardDetailState expected, bool categoriesAvailable, bool hasRoles)
    {
        var first = AgentRunReaderFixture.First;
        var second = AgentRunReaderFixture.Second;
        var third = AgentRunReaderFixture.Third;
        var longLabel = new string('x', 4096);
        var blob = JsonSerializer.Deserialize<JsonElement>($$$"""
            {"kind":"{{{AgentRunCardCatalog.BlobKind}}}","cards":{
                "{{{first}}}":{"name":"Same","typeLine":"Creature","manaCost":{{{manaCost}}},"roles":{{{roles}}},
                   "categories":[null,"","{{{longLabel}}}"]},
                "{{{second}}}":{"name":"Same","typeLine":"Land","manaCost":""},
                "{{{third}}}":{"name":"Earlier"}}{{{marker}}}
            }
            """);
        var store = CreateAuthorizedRun(blobs: [blob], entries:
        [
            AgentRunReaderFixture.Card(second),
            AgentRunReaderFixture.Card(first, zone: AgentZone.CommandZone),
            AgentRunReaderFixture.Card(first),
            AgentRunReaderFixture.Card(third)
        ]);
        var revisionId = Assert.IsType<AgentRunState>(store.Open(RunId.ToString("D")).Value).CurrentRevisionId;
        var reader = CreateReader();

        var read = reader.ReadRevisionDetail(RunId, revisionId);
        var repeat = reader.ReadRevisionDetail(RunId, revisionId);
        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        var revision = Assert.IsType<AgentRunRevisionDetail>(read.Value);
        Assert.Equal(expected, revision.CardDetailState);
        Assert.Equal(categoriesAvailable, revision.CategoryDataAvailable);
        var rows = revision.Decklist;
        var repeatedRows = Assert.IsType<AgentRunRevisionDetail>(repeat.Value).Decklist;
        var tiedIds = new[] { first, second }.Order().ToArray();
        Assert.Equal(new[] { third, tiedIds[0], tiedIds[1], first }, rows.Select(row => row.CardId));
        Assert.Equal(AgentZone.CommandZone, rows[^1].Zone);
        Assert.Equal(rows.Select(row => (row.CardId, row.Zone)), repeatedRows.Select(row => (row.CardId, row.Zone)));

        foreach (var row in rows.Where(row => row.CardId == first))
        {
            var available = expected == AgentCardDetailState.Available;
            Assert.Equal("Same", row.Name);
            Assert.Equal(available ? "Creature" : null, row.TypeLine);
            Assert.Equal(available && manaCost != "42" ? "{G}" : null, row.ManaCost);
            Assert.Equal(hasRoles ? new[] { "Ramp", "Draw" } : null, row.Roles);
            Assert.Equal(available ? new[] { longLabel } : null, row.Categories);
            Assert.Equal(row.Roles, repeatedRows.Single(item => item.CardId == first && item.Zone == row.Zone).Roles);
        }
    }

    /// <summary>Retains the deck when the initial catalog cannot be read.</summary>
    [Fact]
    public void ReadRevisionDetail_UnreadableInitialCatalog_ReturnsBareDeck()
    {
        var card = AgentRunReaderFixture.Card(AgentRunReaderFixture.First, quantity: 3);
        var blob = JsonSerializer.SerializeToElement(new { kind = AgentRunCardCatalog.BlobKind, cards = (object?)null });
        var store = CreateAuthorizedRun(blobs: [blob], entries: [card]);
        var revisionId = Assert.IsType<AgentRunState>(store.Open(RunId.ToString("D")).Value).CurrentRevisionId;

        var read = CreateReader().ReadRevisionDetail(RunId, revisionId);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        Assert.Equal(AgentCardDetailState.Unreadable, read.Value!.CardDetailState);
        var row = Assert.Single(read.Value.Decklist);
        Assert.Equal(card.CardId, row.CardId);
        Assert.Equal(card.Quantity, row.Quantity);
        Assert.Equal(card.Zone, row.Zone);
        Assert.Null(row.Name);
        Assert.Null(row.TypeLine);
        Assert.Null(row.ManaCost);
        Assert.Null(row.Roles);
        Assert.Null(row.Categories);
    }

    /// <summary>Recovers valid extension fields independently of a damaged extension and the initial marker.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadRevisionDetail_BadExtensionPrecedesValidExtension_KeepsReadableDetails(bool hasMarker)
    {
        var first = AgentRunReaderFixture.Card(AgentRunReaderFixture.First);
        var second = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var third = AgentRunReaderFixture.Card(AgentRunReaderFixture.Third);
        var initial = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard> { [first.CardId] = new() { Name = "Initial", TypeLine = "Creature" } })
        {
            CardDetails = hasMarker ? new AgentRunCardDetails { CategoryDataAvailable = true } : null
        };
        var store = CreateAuthorizedRun(blobs: [JsonSerializer.SerializeToElement(initial, AgentRunStore.JsonOptions)],
            entries: [first, second, third]);
        var runId = RunId.ToString("D");
        var revisionId = Assert.IsType<AgentRunState>(store.Open(runId).Value).CurrentRevisionId;
        Assert.Null(store.AppendCatalogExtension(runId, revisionId, JsonSerializer.SerializeToElement(new { kind = "invalid" })).Error);
        Assert.Null(store.AppendCatalogExtension(runId, revisionId, CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard>
        {
            [third.CardId] = new() { Name = "Added", TypeLine = "Artifact", ManaCost = "{2}" }
        })).Error);

        var read = CreateReader().ReadRevisionDetail(RunId, revisionId);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        Assert.Equal("catalog extension invalid", read.Detail);
        Assert.Equal(hasMarker ? AgentCardDetailState.Available : AgentCardDetailState.NotStored, read.Value!.CardDetailState);
        var rows = read.Value.Decklist.ToDictionary(row => row.CardId);
        Assert.All(rows.Values, row => Assert.Null(row.Name));
        Assert.Equal(hasMarker ? "Creature" : null, rows[first.CardId].TypeLine);
        Assert.Null(rows[second.CardId].TypeLine);
        Assert.Equal("Artifact", rows[third.CardId].TypeLine);
        Assert.Equal("{2}", rows[third.CardId].ManaCost);
    }

    /// <summary>A catalog commit after capture changes the next detail read only.</summary>
    [Fact]
    public void ReadRevisionDetail_CatalogExtensionCommittedAfterStateRead_UsesNamesFromCapturedState()
    {
        var card = AgentRunReaderFixture.Card(AgentRunReaderFixture.First);
        var store = CreateAuthorizedRun(
            blobs: [CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [RunId] = new() { Name = "Initial" } })],
            entries: [card]);
        var revisionId = Assert.IsType<AgentRunState>(store.Open(RunId.ToString("D")).Value).CurrentRevisionId;
        var attempts = 0;
        var reader = CreateReader(path =>
        {
            var bytes = AgentRunStore.ReadSharedBytes(path);
            if (Path.GetFileName(path) == "state.json" && ++attempts == 1)
            {
                Assert.Null(store.AppendCatalogExtension(RunId.ToString("D"), revisionId,
                    CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [card.CardId] = new() { Name = "Added" } })).Error);
            }

            return bytes;
        });

        var first = reader.ReadRevisionDetail(RunId, revisionId);
        Assert.Equal(AgentRunReadStatus.Ok, first.Status);
        Assert.Null(Assert.Single(first.Value!.Decklist).Name);
        Assert.Equal(1, attempts);

        var second = reader.ReadRevisionDetail(RunId, revisionId);
        Assert.Equal(AgentRunReadStatus.Ok, second.Status);
        Assert.Equal("Added", Assert.Single(second.Value!.Decklist).Name);
        Assert.Equal(2, attempts);
    }

    /// <summary>Listing catalog-backed runs reads each state file once.</summary>
    [Fact]
    public void ListRuns_RunWithCatalog_ReadsEachStateFileOnce()
    {
        var catalog = CatalogBlob(new Dictionary<Guid, AgentRunCatalogCard> { [RunId] = new() { Name = "Commander" } });
        CreateAuthorizedRun(blobs: [catalog]);
        CreateAuthorizedRun(OtherRunId, blobs: [catalog]);
        var attempts = new Dictionary<string, int>(StringComparer.Ordinal);
        var reader = CreateReader(path =>
        {
            attempts[path] = attempts.GetValueOrDefault(path) + 1;
            return AgentRunStore.ReadSharedBytes(path);
        });

        var listing = reader.ListRuns();

        Assert.Equal(AgentRunReadStatus.Ok, listing.Status);
        Assert.Equal(2, listing.Runs.Count);
        Assert.Equal(1, attempts[Path.Combine(RunDirectory, "state.json")]);
        Assert.Equal(1, attempts[Path.Combine(RunsDirectory, OtherRunId.ToString("D"), "state.json")]);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("truncated")]
    [InlineData("changed")]
    public void ReadOutcome_DamagedUnusedPreviewBlob_ReturnsStateCorrupt(string damage)
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(101,
            AgentRunReaderFixture.Card(AgentRunReaderFixture.First)));
        var preview = run.Preview(removes: [AgentRunReaderFixture.Card(AgentRunReaderFixture.First)]);
        var store = FinishSatisfiedRun(run);
        var state = run.State;
        var hash = state.RevisionPreviews[preview.Id];
        Assert.Contains(hash, state.BlobHashes);
        var path = AgentRunStore.BlobPath(run.RunDirectory, hash);

        if (damage == "deleted")
        {
            File.Delete(path);
        }
        else
        {
            var bytes = File.ReadAllBytes(path);
            if (damage == "truncated")
            {
                File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
            }
            else
            {
                bytes[0] ^= 1;
                File.WriteAllBytes(path, bytes);
            }
        }

        Assert.Equal(AgentErrorCode.StateCorrupt, store.BuildOutcome(run.RunId).Error);
        AssertUnreadableOutcome(run, AgentErrorCode.StateCorrupt);
    }

    private AgentRunStore FinishSatisfiedRun(AgentRunReaderFixture run)
    {
        var store = new AgentRunStore(run.Root, _probe, _clock, retryCount: 0);
        Assert.Null(store.FinishRevision(run.RunId, run.Initial.RevisionId, evaluation: new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Stored finish evaluation.",
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Gates = []
        }).Error);
        var reader = run.CreateReader();
        var read = reader.ReadOutcome(run.RunGuid);
        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, Assert.IsType<AgentRunOutcome>(read.Value).StoppingReason);
        return store;
    }

    private static void AssertUnreadableOutcome(AgentRunReaderFixture run, AgentErrorCode error,
        AgentRunStoreReader? reader = null)
    {
        var read = (reader ?? run.CreateReader()).ReadOutcome(run.RunGuid);
        Assert.Equal(AgentRunReadStatus.Unreadable, read.Status);
        Assert.Equal(error.ToString(), read.Detail);
        Assert.Null(read.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadOutcome_HashValidStateWithInvalidId_ReturnsStateCorrupt(bool wrongRunId)
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(100));
        var store = FinishSatisfiedRun(run);
        var state = run.State;
        WriteOutcomeState(run, wrongRunId
            ? state with { RunId = Guid.Empty }
            : state with { CurrentRevisionId = Guid.Empty });

        Assert.Equal(AgentErrorCode.StateCorrupt, store.BuildOutcome(run.RunId).Error);
        AssertUnreadableOutcome(run, AgentErrorCode.StateCorrupt);
    }

    private static void WriteOutcomeState(AgentRunReaderFixture run, AgentRunState state)
    {
        var payload = JsonSerializer.SerializeToElement(state, AgentRunStore.JsonOptions);
        var envelope = new
        {
            sha256 = AgentHash.Sha256(AgentRunStore.Canonicalize(payload)),
            payload
        };
        File.WriteAllBytes(Path.Combine(run.RunDirectory, "state.json"), JsonSerializer.SerializeToUtf8Bytes(envelope));
    }

    [Fact]
    public void ReadOutcome_SelectedRevisionHashMismatchAfterStateVerification_ReturnsStateCorrupt()
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(100));
        var store = FinishSatisfiedRun(run);
        var hash = run.State.RevisionHashes[run.Initial.RevisionId];
        var revisionPath = AgentRunStore.BlobPath(run.RunDirectory, hash);
        var reader = new AgentRunStoreReader(run.Root, _probe, _clock, path =>
        {
            var bytes = File.ReadAllBytes(path);
            if (path == revisionPath)
            {
                // Why: The reference check sees the original bytes, and the outcome loads valid JSON with a different hash.
                File.AppendAllText(revisionPath, " ");
            }

            return bytes;
        }, retryCount: 0);

        AssertUnreadableOutcome(run, AgentErrorCode.StateCorrupt, reader);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.BuildOutcome(run.RunId).Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadOutcome_UnusableFinishEvidence_ReturnsStateMissing(bool differentRevision)
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(100), AgentMode.Build);
        var store = FinishSatisfiedRun(run);
        var state = run.State;
        var finish = Assert.Single(state.Decisions, decision => decision.Operation == AgentOperation.Finish);
        var damagedFinish = differentRevision
            ? finish with { RevisionId = Guid.NewGuid() }
            : finish with { EvidenceHashes = [] };
        WriteOutcomeState(run, state with
        {
            Decisions = state.Decisions.Select(decision =>
                decision.Operation == AgentOperation.Finish ? damagedFinish : decision).ToArray()
        });

        // Why: The read-only path is intentionally stricter about finish evidence than the locked path.
        AssertUnreadableOutcome(run, AgentErrorCode.StateMissing);
        var locked = store.BuildOutcome(run.RunId);
        Assert.Null(locked.Error);
        var outcome = Assert.IsType<AgentRunOutcome>(locked.Value);
        Assert.True(outcome.IsFinalized);
        Assert.Equal(run.Initial.RevisionId, outcome.SelectedRevisionId);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, outcome.StoppingReason);
    }

    /// <summary>Writes a version one state without a ruling saves member before the first save.</summary>
    [Fact]
    public void ReadRun_NoRulingSaves_ReadsVersionOneWithoutRulingSavesMember()
    {
        CreateAuthorizedRun();
        using var envelope = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RunDirectory, "state.json")));
        var payload = envelope.RootElement.GetProperty("payload");

        Assert.Equal(1, payload.GetProperty("schemaVersion").GetInt32());
        Assert.False(payload.TryGetProperty("rulingSaves", out _));
        var result = CreateReader().ReadRun(RunId);
        Assert.Equal(AgentRunReadStatus.Ok, result.Status);
        Assert.Null(result.Value!.RulingSaves);
    }

    /// <summary>Reads a version two run with a ruling record and preserves its serialized contents.</summary>
    [Fact]
    public void ReadRun_VersionTwoWithRulingSave_RoundTripsStateAndRecord()
    {
        var store = CreateAuthorizedRun();
        var request = new AgentRulingSaveRequest(Guid.NewGuid(), "Test card", AgentRulingSaveScope.All, ["ramp"], [], "Review.");
        var result = store.SaveRuling<AgentRulingSaveRecord?>(RunId.ToString("D"), _ => request,
            record => (true, record));
        Assert.Null(result.Error);
        var read = CreateReader().ReadRun(RunId);
        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        var state = Assert.IsType<AgentRunState>(read.Value);
        Assert.Equal(2, state.SchemaVersion);
        Assert.Equal(result.Value! with { Outcome = AgentRulingSaveOutcome.Saved }, Assert.Single(state.RulingSaves!));

        using var envelope = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RunDirectory, "state.json")));
        var payload = envelope.RootElement.GetProperty("payload");
        Assert.Equal(2, payload.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(AgentRunStore.Canonicalize(payload),
            AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(state, AgentRunStore.JsonOptions)));
    }

    /// <summary>Refuses inconsistent versions and empty ruling lists as corrupt.</summary>
    [Theory]
    [InlineData(2, null)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    [InlineData(1, 0)]
    public void ReadRun_InconsistentRulingSavesSchema_ReturnsUnreadable(int version, int? recordCount)
    {
        var store = CreateAuthorizedRun();
        RewriteStatePayload(payload =>
        {
            payload["schemaVersion"] = version;
            if (recordCount is { } count)
            {
                var record = new AgentRulingSaveRecord(Guid.NewGuid(), Guid.NewGuid(), "Test card",
                    AgentRulingSaveScope.Deck, [], [], "Review.", Now, AgentRulingSaveOutcome.Saved);
                payload["rulingSaves"] = JsonSerializer.SerializeToNode(Enumerable.Repeat(record, count), AgentRunStore.JsonOptions);
            }
        });

        Assert.Equal(AgentErrorCode.StateCorrupt, store.Open(RunId.ToString("D")).Error);
        Assert.Equal(AgentRunReadStatus.Unreadable, CreateReader().ReadRun(RunId).Status);
    }

    /// <summary>Refuses duplicate or empty save ids and undefined scope or outcome values.</summary>
    [Theory]
    [InlineData("duplicate id")]
    [InlineData("empty id")]
    [InlineData("scope")]
    [InlineData("outcome")]
    public void ReadRun_InvalidRulingSaveRecord_ReturnsUnreadable(string invalidField)
    {
        var store = CreateAuthorizedRun();
        var record = new AgentRulingSaveRecord(Guid.NewGuid(), Guid.NewGuid(), "Test card",
            AgentRulingSaveScope.Deck, [], [], "Review.", Now, AgentRulingSaveOutcome.Saved);
        AgentRulingSaveRecord[] records = invalidField switch
        {
            "duplicate id" => [record, record],
            "empty id" => [record with { SaveId = Guid.Empty }],
            "scope" => [record with { Scope = (AgentRulingSaveScope)99 }],
            "outcome" => [record with { Outcome = (AgentRulingSaveOutcome)99 }],
            _ => throw new ArgumentOutOfRangeException(nameof(invalidField))
        };
        RewriteStatePayload(payload =>
        {
            payload["schemaVersion"] = 2;
            payload["rulingSaves"] = JsonSerializer.SerializeToNode(records, AgentRunStore.JsonOptions);
        });

        Assert.Equal(AgentErrorCode.StateCorrupt, store.Open(RunId.ToString("D")).Error);
        Assert.Equal(AgentRunReadStatus.Unreadable, CreateReader().ReadRun(RunId).Status);
    }

    /// <summary>Refuses both ruling writes on an active run without user authorization.</summary>
    [Fact]
    public void SaveRulingAndMarkRulingSaveLeftovers_WithoutUserAuthorization_RefuseWrites()
    {
        var store = CreateAuthorizedRun();
        RewriteStatePayload(payload => payload["runSpec"]!["authorization"]!["authorizedBy"] = (int)AgentAuthority.Unknown);
        var runId = RunId.ToString("D");
        var path = Path.Combine(RunDirectory, "state.json");
        var before = File.ReadAllBytes(path);

        var save = store.SaveRuling<string>(runId,
            _ => throw new InvalidOperationException("The prepare callback must not run."),
            _ => throw new InvalidOperationException("The save callback must not run."));

        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, save.Error);
        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, store.MarkRulingSaveLeftovers(runId).Error);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    private void WriteNewerSchema(bool runSpec, int version)
    {
        CreateAuthorizedRun();
        RewriteStatePayload(payload => (runSpec ? payload["runSpec"]! : payload)["schemaVersion"] = version);
    }

    private void RewriteStatePayload(Action<JsonNode> rewrite)
    {
        var path = Path.Combine(RunDirectory, "state.json");
        var envelope = JsonNode.Parse(File.ReadAllBytes(path))!;
        var payload = envelope["payload"]!;
        rewrite(payload);
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
        File.WriteAllText(path, envelope.ToJsonString());
    }

    private static AgentCommandRunSpec DeckNameDraft(string? deckName) => new()
    {
        SchemaVersion = 1,
        DeckName = deckName,
        Mode = AgentMode.Trim,
        Commanders = [new AgentCommanderSlot { CardId = OtherRunId, Slot = 1 }],
        InitialDeck = [new AgentCardQuantity { CardId = OtherRunId, Quantity = 1, Zone = AgentZone.CommandZone }],
        KnowledgeSource = AgentProvider.Local,
        CanonicalCards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
        {
            [OtherRunId] = new() { Name = "Commander" }
        }
    };

    private static AgentRunSpec SealDeckNameDraft(AgentRunInitRequest request)
    {
        var result = AgentRunInitializer.Initialize(request, new DeckNameBudgetFiles(), Now, () => "ruleset");
        Assert.Null(result.Error);
        return Assert.IsType<AgentRunSpec>(result.Spec);
    }

    private static AgentDeckRevision InitialRevision(AgentRunSpec spec) => new()
    {
        RevisionId = RunId,
        IntentRevisionId = OtherRunId,
        DeckHash = spec.InitialDeckHash,
        CreatedAt = Now,
        Entries = spec.Pool.OriginalEntries,
    };

    private sealed class DeckNameBudgetFiles : IAgentUserBudgetFiles
    {
        public AgentUserBudgetFile Read(string path) => new()
        {
            Limits = new AgentBudget { Observations = 1, Proposals = 1, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(5) },
            ContentHash = "budget-hash",
        };
    }

    private AgentRunStoreReader CreateReader(Func<string, byte[]> readBytes) =>
        new(_root, _probe, _clock, readBytes, retryDelay: TimeSpan.Zero);

    private AgentRunStoreReader CreateReader() => new(_root, _probe, _clock);

    private static JsonElement CatalogBlob(IReadOnlyDictionary<Guid, AgentRunCatalogCard> cards) =>
        JsonSerializer.SerializeToElement(new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, cards), AgentRunStore.JsonOptions);

    private AgentRunStore CreateAuthorizedRun(Guid? runId = null, IReadOnlyList<AgentCommanderSlot>? commanders = null,
        IReadOnlyList<JsonElement>? blobs = null, IReadOnlyList<AgentCardQuantity>? entries = null)
    {
        var id = runId ?? RunId;
        var store = new AgentRunStore(_root, _probe, _clock, retryCount: 0, retryDelay: TimeSpan.Zero);
        var initial = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = Guid.NewGuid().ToString("D"),
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = Now,
            Entries = entries ?? [],
        };
        var spec = new AgentRunSpec
        {
            RunId = id,
            Commanders = commanders ?? Array.Empty<AgentCommanderSlot>(),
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
        Assert.Null(store.Create(spec, initial, blobs).Error);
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
