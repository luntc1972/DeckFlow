using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentRunStoreRulingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly AgentRulingSaveRequest Request = new(
        AgentRunReaderFixture.First, "Fixture First", AgentRulingSaveScope.Deck, ["ramp"], ["draw"], "Reviewed card roles.");

    /// <summary>Commits the pending record before the save callback and then commits its result.</summary>
    [Fact]
    public void SaveRuling_ReportsSaved_CommitsPendingThenSaved()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        var result = store.SaveRuling<AgentRulingSaveRecord?>(run.RunId, _ => Request, record =>
        {
            var committed = AgentRunStore.ReadCommittedState(run.RunDirectory, run.RunGuid)!;
            Assert.Equal(2, committed.SchemaVersion);
            Assert.Equal(record, Assert.Single(committed.RulingSaves!));
            Assert.NotEqual(Guid.Empty, record.SaveId);
            Assert.Equal(Request.CardId, record.CardId);
            Assert.Equal(Request.CardName, record.CardName);
            Assert.Equal(Request.Scope, record.Scope);
            Assert.Equal<string>(Request.RolesAdded, record.RolesAdded);
            Assert.Equal<string>(Request.RolesRemoved, record.RolesRemoved);
            Assert.Equal(Request.Reason, record.Reason);
            Assert.Equal(Now, record.RecordedAt);
            Assert.Equal(AgentRulingSaveOutcome.Pending, record.Outcome);
            return (true, record);
        });

        Assert.Null(result.Error);
        Assert.Equal(result.Value! with { Outcome = AgentRulingSaveOutcome.Saved }, Assert.Single(run.State.RulingSaves!));
    }

    /// <summary>Keeps the earlier record and appends a failed second save in order.</summary>
    [Fact]
    public void SaveRuling_SecondSaveReportsFailed_AppendsFailedAfterSaved()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        SaveWithOutcome(run, store, saved: true);
        var first = Assert.Single(run.State.RulingSaves!);
        SaveWithOutcome(run, store, saved: false);

        Assert.Collection(run.State.RulingSaves!,
            record => Assert.Equal(first, record),
            record =>
            {
                Assert.Equal(AgentRulingSaveOutcome.Failed, record.Outcome);
                Assert.NotEqual(first.SaveId, record.SaveId);
            });
    }

    /// <summary>Propagates a prepare exception without changing the committed file.</summary>
    [Fact]
    public void SaveRuling_PrepareThrows_PropagatesExceptionWithoutWriting()
    {
        using var run = CreateRun();
        var path = Path.Combine(run.RunDirectory, "state.json");
        var before = File.ReadAllBytes(path);

        var error = new InvalidOperationException("Preparation stopped.");
        var thrown = Assert.Throws<InvalidOperationException>(() =>
            CreateStore(run).SaveRuling<string>(run.RunId, _ => throw error,
                _ => throw new InvalidOperationException("The save callback must not run.")));

        Assert.Same(error, thrown);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    /// <summary>Propagates a callback storage exception and leaves the attempt pending on disk.</summary>
    [Fact]
    public void SaveRuling_SaveThrows_PropagatesExceptionAndLeavesPending()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        var error = new IOException("Save was interrupted.");

        var thrown = Assert.Throws<IOException>(() =>
            store.SaveRuling<string>(run.RunId, _ => Request, _ => throw error));

        Assert.Same(error, thrown);
        Assert.Equal(AgentRulingSaveOutcome.Pending, Assert.Single(run.State.RulingSaves!).Outcome);
    }

    /// <summary>Propagates a prepare exception and keeps the committed leftover recovery without writing a new record.</summary>
    [Fact]
    public void SaveRuling_LeftoverPendingAndPrepareThrows_CommitsUnconfirmedWithoutAppending()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        LeavePending(run, store);
        var pending = Assert.Single(run.State.RulingSaves!);

        var expected = pending with { Outcome = AgentRulingSaveOutcome.Unconfirmed };
        var error = new InvalidOperationException("Preparation stopped.");
        var thrown = Assert.Throws<InvalidOperationException>(() => store.SaveRuling<string>(run.RunId, state =>
        {
            Assert.Equal(expected, Assert.Single(state.RulingSaves!));
            var onDisk = AgentRunStore.ReadCommittedState(run.RunDirectory, run.RunGuid)!;
            Assert.Equal(expected, Assert.Single(onDisk.RulingSaves!));
            throw error;
        }, _ => throw new InvalidOperationException("The save callback must not run.")));

        Assert.Same(error, thrown);
        Assert.Equal(expected, Assert.Single(run.State.RulingSaves!));
    }

    /// <summary>Marks only the pending record and leaves all completed outcomes intact.</summary>
    [Fact]
    public void MarkRulingSaveLeftovers_MixedOutcomes_MarksOnlyPendingUnconfirmed()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        SaveWithOutcome(run, store, saved: true);
        SaveWithOutcome(run, store, saved: false);
        LeavePending(run, store);
        var before = run.State.RulingSaves!;
        var expected = new[] { before[0], before[1], before[2] with { Outcome = AgentRulingSaveOutcome.Unconfirmed } };

        var result = store.MarkRulingSaveLeftovers(run.RunId);

        Assert.Null(result.Error);
        Assert.Equal<AgentRulingSaveRecord>(expected, result.Value!.RulingSaves!);
        Assert.Equal<AgentRulingSaveRecord>(expected, run.State.RulingSaves!);
    }

    /// <summary>Refuses both callbacks on a finalized run and leaves its pending record untouched.</summary>
    [Fact]
    public void SaveRuling_FinalizedRun_RefusesCallbacksAndPreservesPending()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        LeavePending(run, store);
        Finalize(run, store);

        var result = store.SaveRuling<string>(run.RunId,
            _ => throw new InvalidOperationException("The prepare callback must not run."),
            _ => throw new InvalidOperationException("The save callback must not run."));

        Assert.Equal(AgentErrorCode.RunFinalized, result.Error);
        Assert.Equal(AgentRulingSaveOutcome.Pending, Assert.Single(run.State.RulingSaves!).Outcome);
    }

    /// <summary>Returns the finalized state without marking its pending record.</summary>
    [Fact]
    public void MarkRulingSaveLeftovers_FinalizedRun_PreservesPending()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        LeavePending(run, store);
        Finalize(run, store);
        var path = Path.Combine(run.RunDirectory, "state.json");
        var before = File.ReadAllBytes(path);

        var result = store.MarkRulingSaveLeftovers(run.RunId);

        Assert.Null(result.Error);
        Assert.NotNull(result.Value!.Finalization);
        Assert.Equal(AgentRulingSaveOutcome.Pending, Assert.Single(result.Value.RulingSaves!).Outcome);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    /// <summary>Includes the ordered ruling saves and nested role keys in state equality and hashing.</summary>
    [Fact]
    public void Equals_RulingSaveLists_UsesRecordContentAndOrder()
    {
        using var run = CreateRun();
        var store = CreateStore(run);
        SaveWithOutcome(run, store, saved: true);
        SaveWithOutcome(run, store, saved: false);
        var state = run.State;
        var records = state.RulingSaves!;
        var restored = JsonSerializer.Deserialize<AgentRulingSaveRecord[]>(
            JsonSerializer.Serialize(records, AgentRunStore.JsonOptions), AgentRunStore.JsonOptions)!;
        var equal = state with { RulingSaves = restored };
        var reordered = state with { RulingSaves = records.Reverse().ToArray() };
        var changed = state with { RulingSaves = [records[0] with { RolesRemoved = ["removal"] }, records[1]] };

        Assert.Equal(state, equal);
        Assert.Equal(state.GetHashCode(), equal.GetHashCode());
        Assert.NotEqual(state, reordered);
        Assert.NotEqual(state, changed);
    }

    private static AgentRunReaderFixture CreateRun() => new(AgentRunReaderFixture.Deck(100));

    private static AgentRunStore CreateStore(AgentRunReaderFixture run) =>
        new(run.Root, new Probe(), new FixedClock(), retryCount: 0);

    private static void SaveWithOutcome(AgentRunReaderFixture run, AgentRunStore store, bool saved)
    {
        var result = store.SaveRuling(run.RunId, _ => Request, _ => (saved, true));
        Assert.Null(result.Error);
        Assert.True(result.Value);
    }

    private static void LeavePending(AgentRunReaderFixture run, AgentRunStore store) =>
        Assert.Throws<InvalidOperationException>(() => store.SaveRuling<string>(run.RunId, _ => Request,
            _ => throw new InvalidOperationException("Save was interrupted.")));

    private static void Finalize(AgentRunReaderFixture run, AgentRunStore store) =>
        Assert.Null(store.FinishRevision(run.RunId, run.Initial.RevisionId, evaluation: new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Stored finish evaluation.",
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Gates = []
        }).Error);

    private sealed class Probe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
