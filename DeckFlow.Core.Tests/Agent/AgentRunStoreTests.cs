using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises run-root rejection, first commit, and interrupted-write recovery.</summary>
public sealed partial class AgentRunStoreTests : IDisposable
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

    /// <summary>Admits an allow-listed Linux run root and proceeds to state lookup.</summary>
    [Fact]
    public void Open_LocalLinuxRoot_ProceedsToStateLookup()
    {
        var probe = new Probe(AgentRunRootVolume.LocalLinux);
        var store = CreateStore(probe);

        Assert.Equal(AgentErrorCode.StateMissing, store.Open(Guid.NewGuid().ToString("D")).Error);
        Assert.Equal(Path.GetFullPath(_root), probe.LastPath);
    }

    /// <summary>Checks the mount classification before rejecting a symlinked root component.</summary>
    [LinuxFact]
    public void Open_SymlinkedRootComponent_PreservesRejectionPrecedence()
    {
        var target = Directory.CreateDirectory(Path.Combine(_root, "target"));
        var link = Path.Combine(_root, "link");
        Directory.CreateSymbolicLink(link, target.FullName);
        var runRoot = Path.Combine(link, "data");
        var runId = Guid.NewGuid().ToString("D");
        var rejectingStore = new AgentRunStore(runRoot, new Probe(AgentRunRootVolume.Unknown), new FixedClock());
        var acceptingStore = new AgentRunStore(runRoot, new Probe(AgentRunRootVolume.LocalLinux), new FixedClock());

        Assert.Equal(AgentErrorCode.RunRootRejected, rejectingStore.Open(runId).Error);
        Assert.Equal(AgentErrorCode.PathTraversal, acceptingStore.Open(runId).Error);
        Assert.False(Directory.Exists(Path.Combine(target.FullName, "data")));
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
        if (!OperatingSystem.IsWindows())
        {
            AgentStoreTestDirectories.Create(Path.GetDirectoryName(runDirectory)!);
        }

        AgentStoreTestDirectories.Create(runDirectory);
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

        var (authorizedRunId, spec, initial) = CreateAuthorizedRun(store);
        var authorizedRunDirectory = Path.Combine(_root, "agent-runs", authorizedRunId);
        if (OperatingSystem.IsWindows())
        {
            var acl = new DirectoryInfo(authorizedRunDirectory).GetAccessControl(AccessControlSections.Access);
            using var identity = WindowsIdentity.GetCurrent();
            var user = Assert.IsType<SecurityIdentifier>(identity.User);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var principals = new HashSet<IdentityReference>();
            Assert.True(acl.AreAccessRulesProtected);
            var rules = acl.GetAccessRules(includeExplicit: true, includeInherited: true, targetType: typeof(SecurityIdentifier));
            foreach (FileSystemAccessRule rule in rules)
            {
                principals.Add(rule.IdentityReference);
                Assert.False(rule.IsInherited);
                Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
                Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
            }

            Assert.DoesNotContain(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), principals);
            Assert.DoesNotContain(new SecurityIdentifier(WellKnownSidType.WorldSid, null), principals);
            Assert.True(principals.SetEquals([user, system]));
        }

        Assert.Null(store.Reserve(authorizedRunId, AgentOperation.Observe).Error);
        var charged = Assert.IsType<AgentRunState>(store.Open(authorizedRunId).Value);
        Assert.Equal(1, charged.GetChargedCost().Observations);
        var statePath = Path.Combine(authorizedRunDirectory, "state.json");
        var originalState = File.ReadAllBytes(statePath);

        Assert.Equal(AgentErrorCode.InvalidRunInput, store.Save(charged with { Reservations = [] }).Error);
        Assert.Equal(originalState, File.ReadAllBytes(statePath));
        Assert.Equal(AgentErrorCode.RunAlreadyExists, store.Create(spec, initial).Error);
        Assert.Equal(originalState, File.ReadAllBytes(statePath));
        var stillCharged = Assert.IsType<AgentRunState>(store.Open(authorizedRunId).Value);
        Assert.Equal(charged.GetChargedCost(), stillCharged.GetChargedCost());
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
        using var blob = JsonDocument.Parse("""{"evidence":1}""");
        var committed = Assert.IsType<AgentRunState>(store.Save(state, [blob.RootElement]).Value);

        var runDirectory = Path.Combine(_root, "agent-runs", runId);
        var statePath = Path.Combine(runDirectory, "state.json");
        var committedBytes = File.ReadAllBytes(statePath);
        var blobPath = Path.Combine(runDirectory, "blobs", Assert.Single(committed.BlobHashes) + ".json");
        var blobBytes = File.ReadAllBytes(blobPath);
        var blobTempPath = blobPath + ".tmp-" + Guid.NewGuid().ToString("D");
        File.WriteAllText(blobTempPath, "{");
        var tempPath = statePath + ".tmp-" + Guid.NewGuid().ToString("D");
        File.WriteAllText(tempPath, """{"payload":""");
        var lockPath = Path.Combine(_root, "agent-runs", runId, "run.lock");
        using (var processLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(AgentErrorCode.RunLocked, store.Open(runId).Error);
            Assert.Equal(AgentErrorCode.RunLocked, store.Save(state).Error);
            Assert.True(File.Exists(tempPath));
            Assert.True(File.Exists(blobTempPath));
        }

        var recovered = store.Open(runId);
        Assert.Null(recovered.Error);
        Assert.Equal(state.CurrentRevisionId, recovered.Value?.CurrentRevisionId);
        Assert.False(File.Exists(tempPath));
        Assert.False(File.Exists(blobTempPath));
        Assert.Equal(committedBytes, File.ReadAllBytes(statePath));
        Assert.Equal(blobBytes, File.ReadAllBytes(blobPath));

        File.WriteAllText(blobTempPath, "{");
        Assert.Null(store.Save(committed).Error);
        Assert.False(File.Exists(blobTempPath));
        Assert.Equal(blobBytes, File.ReadAllBytes(blobPath));

        var original = File.ReadAllText(statePath);
        var edited = original.Replace(state.CurrentRevisionId.ToString("D"), Guid.NewGuid().ToString("D"), StringComparison.Ordinal);
        Assert.NotEqual(original, edited);
        File.WriteAllText(statePath, edited);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.Open(runId).Error);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.Save(state).Error);
        Assert.Equal(edited, File.ReadAllText(statePath));
    }

    /// <summary>Charges a pending operation across store instances.</summary>
    [Fact]
    public void Reserve_InterruptedOperation_RemainsCharged()
    {
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var (runId, _, _) = CreateAuthorizedRun(store, observations: 1);
        var reservation = Assert.IsType<AgentReservation>(store.Reserve(runId, AgentOperation.Observe).Value);
        Assert.NotEqual(Guid.Empty, reservation.ReservationId);
        Assert.Equal(Now, reservation.CreatedAt);
        Assert.Equal(AgentCostTable.For(AgentOperation.Observe), reservation.Cost);

        store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var reopened = Assert.IsType<AgentRunState>(store.Open(runId).Value);
        Assert.Equal(reservation, Assert.Single(reopened.Reservations));
        Assert.Equal(AgentReservationStatus.Pending, reservation.Status);
        Assert.Equal(1, reopened.GetChargedCost().Observations);
        Assert.Equal(AgentErrorCode.BudgetExhausted, store.Reserve(runId, AgentOperation.Observe).Error);

        var completed = Assert.IsType<AgentRunState>(store.Complete(runId, reservation.ReservationId, AgentReservationStatus.Abandoned).Value);
        Assert.Equal(AgentReservationStatus.Abandoned, Assert.Single(completed.Reservations).Status);
        Assert.Equal(1, completed.GetChargedCost().Observations);
        Assert.Equal(AgentErrorCode.BudgetExhausted, store.Reserve(runId, AgentOperation.Observe).Error);
    }

    /// <summary>Serializes independent store instances against the same observation limit.</summary>
    [Fact]
    public void Reserve_ConcurrentAttempts_NoOverspend()
    {
        const int limit = 4;
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var (runId, _, _) = CreateAuthorizedRun(store, observations: limit);
        Assert.Null(store.Reserve(runId, AgentOperation.Observe).Error);

        var outcomes = RunOnThreads(8, candidate => candidate.Reserve(runId, AgentOperation.Observe));

        Assert.Equal(limit - 1, outcomes.Count(outcome => outcome.Error is null));
        Assert.All(outcomes, outcome => Assert.True(outcome.Error is null or AgentErrorCode.BudgetExhausted or AgentErrorCode.RunLocked));
        var state = Assert.IsType<AgentRunState>(store.Open(runId).Value);
        Assert.Equal(limit, state.GetChargedCost().Observations);
        Assert.Equal(limit, state.Reservations.Select(reservation => reservation.ReservationId).Distinct().Count());

        var lockPath = Path.Combine(_root, "agent-runs", runId, "run.lock");
        using (var processLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(AgentErrorCode.RunLocked, store.Reserve(runId, AgentOperation.Preview).Error);
        }

        Assert.Equal(0, Assert.IsType<AgentRunState>(store.Open(runId).Value).GetChargedCost().Proposals);
    }

    /// <summary>Preserves the authorization and charges across rejected restart requests.</summary>
    [Fact]
    public void Restart_ModelAuthCannotResetBudget_Rejects()
    {
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var (runId, spec, initial) = CreateAuthorizedRun(store, observations: 1);
        Assert.Null(store.Reserve(runId, AgentOperation.Observe).Error);
        var statePath = Path.Combine(_root, "agent-runs", runId, "state.json");
        var original = File.ReadAllText(statePath);
        var authorization = spec.Authorization;
        var raisedBudget = authorization.Budget with { Limits = authorization.Budget.Limits with { Observations = 9 } };

        store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, store.Open(runId, authorization with { AuthorizedBy = AgentAuthority.Model, Budget = raisedBudget }).Error);
        Assert.Equal(AgentErrorCode.BudgetOverrideForbidden, store.Open(runId, authorization with { Budget = raisedBudget }).Error);
        Assert.Equal(AgentErrorCode.BudgetOverrideForbidden, store.Open(runId, authorization with { RunFamilyId = Guid.NewGuid() }).Error);
        Assert.Equal(AgentErrorCode.BudgetOverrideForbidden, store.Open(runId, authorization with { InputHash = "changed" }).Error);
        Assert.Equal(AgentErrorCode.BudgetOverrideForbidden, store.Open(runId, authorization with { Mode = AgentMode.Build }).Error);
        Assert.Equal(AgentErrorCode.BudgetOverrideForbidden, store.Open(runId, authorization with { KnowledgeSource = AgentProvider.Spellbook }).Error);
        Assert.Equal(AgentErrorCode.RunAlreadyExists, store.Create(spec, initial).Error);
        var reopened = Assert.IsType<AgentRunState>(store.Open(runId, authorization).Value);
        Assert.Equal(authorization.Budget, reopened.RunSpec.Authorization.Budget);
        Assert.Equal(1, reopened.GetChargedCost().Observations);
        Assert.Equal(original, File.ReadAllText(statePath));

        var childId = Guid.NewGuid();
        var child = spec with
        {
            RunId = childId,
            ParentRunId = spec.RunId,
            Authorization = authorization with
            {
                RunFamilyId = childId,
                Budget = authorization.Budget with { Limits = authorization.Budget.Limits with { Observations = 2 } },
            },
        };
        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, store.Create(child with { Authorization = child.Authorization with { AuthorizedBy = AgentAuthority.Model } }, initial).Error);
        var childInitial = initial with { RevisionId = Guid.NewGuid() };
        Assert.Equal(AgentErrorCode.ParentRunNotFound, store.Create(child with { ParentRunId = Guid.NewGuid() }, childInitial).Error);

        var tamperedParent = original.Replace(spec.RunId.ToString("D"), childId.ToString("D"), StringComparison.Ordinal);
        Assert.NotEqual(original, tamperedParent);
        File.WriteAllText(statePath, tamperedParent);
        Assert.Equal(AgentErrorCode.ParentRunNotFound, store.Create(child, childInitial).Error);
        Assert.Equal(AgentErrorCode.StateMissing, store.Open(childId.ToString("D")).Error);
        File.WriteAllText(statePath, original);

        var created = Assert.IsType<AgentRunState>(store.Create(child, childInitial).Value);
        Assert.Equal(spec.RunId, created.RunSpec.ParentRunId);
        Assert.Equal(child.Authorization.Budget, created.RunSpec.Authorization.Budget);
        Assert.Equal(childInitial.RevisionId, Assert.Single(created.RevisionHashes).Key);
        Assert.Empty(created.Reservations);
        Assert.Equal(original, File.ReadAllText(statePath));
    }

    /// <summary>Restores a snapshot after exhaustion without reducing any charge.</summary>
    [Fact]
    public void Rollback_ExhaustedBudget_NoRefund()
    {
        var clock = new FixedClock();
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs), clock);
        var (runId, spec, initial) = CreateAuthorizedRun(store, observations: 1);
        var revision = CreateRevision(initial.RevisionId);
        Assert.Null(store.Reserve(runId, AgentOperation.Observe).Error);
        var proposal = Assert.IsType<AgentReservation>(store.Reserve(runId, AgentOperation.Preview).Value);
        Assert.Equal(AgentErrorCode.InvalidRunInput, store.Reserve(runId, AgentOperation.Apply).Error);
        Assert.Null(store.Apply(runId, initial.RevisionId, revision).Error);
        Assert.Equal(AgentErrorCode.BudgetExhausted, store.Reserve(runId, AgentOperation.Observe).Error);
        Assert.Equal(AgentErrorCode.BudgetExhausted, store.Reserve(runId, AgentOperation.Preview).Error);
        Assert.Equal(AgentErrorCode.BudgetExhausted, store.Apply(runId, revision.RevisionId, CreateRevision(revision.RevisionId)).Error);

        clock.UtcNow = spec.Authorization.Budget.Deadline;
        Assert.Equal(AgentErrorCode.DeadlineExpired, store.Reserve(runId, AgentOperation.Observe).Error);
        Assert.Equal(AgentErrorCode.DeadlineExpired, store.Reserve(runId, AgentOperation.Preview).Error);
        Assert.Equal(AgentErrorCode.DeadlineExpired, store.Apply(runId, revision.RevisionId, CreateRevision(revision.RevisionId)).Error);
        Assert.Null(store.Complete(runId, proposal.ReservationId, AgentReservationStatus.Failed).Error);
        Assert.Null(store.Reject(runId, Guid.NewGuid()).Error);
        Assert.Null(store.Open(runId).Error);
        var rolledBack = Assert.IsType<AgentRunState>(store.Rollback(runId, revision.RevisionId).Value);
        Assert.Equal(initial.RevisionId, rolledBack.CurrentRevisionId);
        Assert.Equal(new AgentCost { Observations = 1, Proposals = 1, AcceptedRevisions = 1 }, rolledBack.GetChargedCost());
        Assert.Equal(new[] { AgentOperation.Apply, AgentOperation.Reject, AgentOperation.Rollback }, rolledBack.Decisions.Select(decision => decision.Operation));
        Assert.Null(store.Finish(runId, initial.RevisionId).Error);
    }

    /// <summary>Allows only one competing transition from a particular current revision.</summary>
    [Fact]
    public void ApplyAndRollback_ConcurrentStaleMutation_Rejects()
    {
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var (runId, _, initial) = CreateAuthorizedRun(store, acceptedRevisions: 3);

        var applies = RunOnThreads(2, candidate => candidate.Apply(runId, initial.RevisionId, CreateRevision(initial.RevisionId)));
        var winner = Assert.IsType<AgentRunState>(Assert.Single(applies, outcome => outcome.Error is null).Value);
        Assert.Equal(AgentErrorCode.StaleRevision, Assert.Single(applies, outcome => outcome.Error is not null).Error);
        Assert.Equal(1, winner.GetChargedCost().AcceptedRevisions);
        var applied = Assert.IsType<AgentDeckRevision>(store.ReadRevision(runId, winner.CurrentRevisionId).Value);
        Assert.Equal(initial.RevisionId, applied.BaseRevisionId);

        var rollbacks = RunOnThreads(2, candidate => candidate.Rollback(runId, winner.CurrentRevisionId));
        var restored = Assert.IsType<AgentRunState>(Assert.Single(rollbacks, outcome => outcome.Error is null).Value);
        Assert.Equal(AgentErrorCode.StaleRevision, Assert.Single(rollbacks, outcome => outcome.Error is not null).Error);
        Assert.Equal(initial.RevisionId, restored.CurrentRevisionId);
        Assert.Equal(1, restored.GetChargedCost().AcceptedRevisions);
        Assert.Equal(Assert.Single(winner.Decisions), restored.Decisions[0]);
        Assert.Equal(2, restored.Decisions.Count);
    }

    /// <summary>Returns the original final result and keeps finalized state read-only.</summary>
    [Fact]
    public void Finish_RepeatedInvocation_SameResult()
    {
        var clock = new FixedClock();
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs), clock);
        var (runId, spec, initial) = CreateAuthorizedRun(store);
        var reservation = Assert.IsType<AgentReservation>(store.Reserve(runId, AgentOperation.Observe).Value);
        var revision = CreateRevision(initial.RevisionId);
        Assert.Null(store.Apply(runId, initial.RevisionId, revision).Error);
        Assert.Equal(AgentErrorCode.RevisionNotFound, store.Finish(runId, Guid.NewGuid()).Error);

        var first = Assert.IsType<AgentRunFinalization>(store.Finish(runId, initial.RevisionId).Value);
        Assert.Equal(initial.RevisionId, first.SelectedRevisionId);
        Assert.Equal(initial.DeckHash, first.DeckHash);
        Assert.Equal(Now, first.FinalizedAt);
        clock.UtcNow = Now.AddHours(1);
        store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs), clock);
        Assert.Equal(first, store.Finish(runId, initial.RevisionId).Value);
        Assert.Equal(AgentErrorCode.RunFinalized, store.Finish(runId, revision.RevisionId).Error);
        Assert.Equal(AgentErrorCode.RunFinalized, store.Reserve(runId, AgentOperation.Observe).Error);
        Assert.Equal(AgentErrorCode.RunFinalized, store.Complete(runId, reservation.ReservationId, AgentReservationStatus.Succeeded).Error);
        Assert.Equal(AgentErrorCode.RunFinalized, store.Apply(runId, revision.RevisionId, CreateRevision(revision.RevisionId)).Error);
        Assert.Equal(AgentErrorCode.RunFinalized, store.Reject(runId, Guid.NewGuid()).Error);
        Assert.Equal(AgentErrorCode.RunFinalized, store.Rollback(runId, revision.RevisionId).Error);
        Assert.Equal(AgentErrorCode.RunFinalized, store.Create(spec, initial).Error);

        var state = Assert.IsType<AgentRunState>(store.Open(runId, spec.Authorization).Value);
        Assert.Equal(Now, state.UpdatedAt);
        Assert.Equal(new[] { AgentOperation.Apply, AgentOperation.Finish }, state.Decisions.Select(decision => decision.Operation));
        Assert.Equal(first, state.Finalization);
    }

    /// <summary>Removes the isolated test directory.</summary>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void LegacyInitialRevisionWithoutSnapshot_EvidenceReadsReportStateMissing()
    {
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var (runId, _, initial) = CreateAuthorizedRun(store);
        var state = Assert.IsType<AgentRunState>(store.Open(runId).Value);
        var legacy = state with { RevisionHashes = new Dictionary<Guid, string>() };
        var statePath = Path.Combine(_root, "agent-runs", runId, "state.json");
        var payload = JsonSerializer.SerializeToElement(legacy, AgentRunStore.JsonOptions);
        var hash = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        File.WriteAllText(statePath, JsonSerializer.Serialize(new { sha256 = hash, payload }));

        Assert.Equal(AgentErrorCode.StateMissing, store.ReadRevision(runId, initial.RevisionId).Error);
        Assert.Equal(AgentErrorCode.StateMissing, store.ReadFinishCandidate(runId, initial.RevisionId).Error);
        Assert.Equal(AgentErrorCode.StateMissing, store.ReadRevisionPackageEvidence(runId, initial.RevisionId).Error);
    }

    [Fact]
    public void Finalization_PackageEvidenceId_RoundTripsAndParticipatesInStateEquality()
    {
        var store = CreateStore(new Probe(AgentRunRootVolume.LocalFixedNtfs));
        var (runId, _, initial) = CreateAuthorizedRun(store);
        Assert.Null(store.Finish(runId, initial.RevisionId).Error);
        var original = Assert.IsType<AgentRunState>(store.Open(runId).Value);
        var options = AgentRunStore.JsonOptions;
        var oldJson = JsonSerializer.Serialize(original, options);
        var first = Assert.IsType<AgentRunState>(JsonSerializer.Deserialize<AgentRunState>(oldJson, options));
        var second = Assert.IsType<AgentRunState>(JsonSerializer.Deserialize<AgentRunState>(oldJson, options));

        var firstFinalization = Assert.IsType<AgentRunFinalization>(first.Finalization);
        var secondFinalization = Assert.IsType<AgentRunFinalization>(second.Finalization);
        Assert.Equal(firstFinalization, secondFinalization);
        Assert.Equal(firstFinalization.GetHashCode(), secondFinalization.GetHashCode());
        Assert.Equal(oldJson, JsonSerializer.Serialize(first, options));
        using var oldDocument = JsonDocument.Parse(oldJson);
        Assert.False(oldDocument.RootElement.GetProperty("finalization").TryGetProperty("packageEvidenceId", out _));

        var recorded = first with { Finalization = first.Finalization! with { PackageEvidenceId = Guid.NewGuid() } };
        var withId = Assert.IsType<AgentRunState>(
            JsonSerializer.Deserialize<AgentRunState>(JsonSerializer.Serialize(recorded, options), options));
        Assert.Equal(recorded.Finalization!.PackageEvidenceId, withId.Finalization!.PackageEvidenceId);
        Assert.Equal(recorded.Finalization, withId.Finalization);
        Assert.Equal(recorded.Finalization!.GetHashCode(), withId.Finalization!.GetHashCode());
        Assert.Equal(recorded, recorded with { Finalization = withId.Finalization });

        var changedId = recorded with { Finalization = recorded.Finalization! with { PackageEvidenceId = Guid.NewGuid() } };
        Assert.NotEqual(recorded.Finalization, changedId.Finalization);
        Assert.NotEqual(recorded, changedId);
    }

    private AgentRunStore CreateStore(Probe probe, FixedClock? clock = null) =>
        new(_root, probe, clock ?? new FixedClock(), retryCount: 0, retryDelay: TimeSpan.Zero);

    private static (string RunId, AgentRunSpec Spec, AgentDeckRevision Initial) CreateAuthorizedRun(
        AgentRunStore store, int observations = 1, int acceptedRevisions = 1)
    {
        var runId = Guid.NewGuid();
        var initial = CreateRevision(null);
        var spec = new AgentRunSpec
        {
            RunId = runId,
            InitialDeckHash = initial.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                InputHash = initial.DeckHash,
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = observations, Proposals = 1, AcceptedRevisions = acceptedRevisions, Duration = TimeSpan.FromMinutes(5) },
                    StartedAt = Now,
                    Deadline = Now.AddMinutes(5),
                },
            },
        };
        Assert.Null(store.Create(spec, initial).Error);
        return (runId.ToString("D"), spec, initial);
    }

    private static AgentDeckRevision CreateRevision(Guid? baseRevisionId) => new()
    {
        RevisionId = Guid.NewGuid(),
        BaseRevisionId = baseRevisionId,
        DeckHash = Guid.NewGuid().ToString("D"),
        IntentRevisionId = Guid.NewGuid(),
        CreatedAt = Now,
    };

    private T[] RunOnThreads<T>(int count, Func<AgentRunStore, T> action)
    {
        using var start = new Barrier(count);
        var results = new T[count];
        var errors = new Exception?[count];
        var threads = Enumerable.Range(0, count).Select(index => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                var store = new AgentRunStore(_root, new Probe(AgentRunRootVolume.LocalFixedNtfs), new FixedClock(),
                    retryCount: 500, retryDelay: TimeSpan.FromMilliseconds(2));
                results[index] = action(store);
            }
            catch (Exception exception)
            {
                errors[index] = exception;
            }
        })).ToArray();

        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        Assert.All(errors, error => Assert.Null(error));
        return results;
    }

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
        public DateTimeOffset UtcNow { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
