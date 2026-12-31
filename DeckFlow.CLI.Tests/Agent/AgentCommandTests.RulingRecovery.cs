using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private static readonly TimeSpan RulingRaceTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Serializes finish behind a ruling save so the finalized run retains the saved record.</summary>
    [Fact]
    public async Task Ruling_FinishDuringSave_FinalizesAfterSavedRecordCommits()
    {
        using var run = new RulingFixture();
        await run.InitAsync();

        await RaceRulingSaveAsync(run, store => FinishRulingTestRevision(run, store), beforePublish: false);

        var state = run.State;
        Assert.NotNull(state.Finalization);
        var record = Assert.Single(state.RulingSaves!);
        Assert.Equal(Cut, record.CardId);
        Assert.Equal(AgentRulingSaveOutcome.Saved, record.Outcome);
        Assert.Equal(record.CardName, Assert.Single(run.Rulings.Read().Decks[RulingFixture.DeckName]).Name);
    }

    /// <summary>Serializes a card-removing apply behind the save against the original revision.</summary>
    [Fact]
    public async Task Ruling_ApplyRemovingCardDuringSave_AppliesAfterSavedRecordCommits()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        var baseline = Require(run.Store.ReadRevision(run.RunId, run.InitialId));
        Assert.Contains(baseline.Entries, entry => entry.CardId == Cut);
        var entries = baseline.Entries.Where(entry => entry.CardId != Cut).ToArray();
        var candidate = baseline with
        {
            RevisionId = Guid.NewGuid(),
            BaseRevisionId = baseline.RevisionId,
            Entries = entries,
            DeckHash = AgentRunStore.ComputeDeckContentHash(entries)
        };

        var applied = await RaceRulingSaveAsync(run,
            store => store.Apply(run.RunId, baseline.RevisionId, candidate), beforePublish: true);

        Assert.Equal(candidate.RevisionId, applied.CurrentRevisionId);
        var committed = Require(run.Store.ReadRevision(run.RunId, applied.CurrentRevisionId));
        Assert.DoesNotContain(committed.Entries, entry => entry.CardId == Cut);
        var record = Assert.Single(applied.RulingSaves!);
        Assert.Equal(Cut, record.CardId);
        Assert.Equal(AgentRulingSaveOutcome.Saved, record.Outcome);
        Assert.Equal(record.CardName, Assert.Single(run.Rulings.Read().Decks[RulingFixture.DeckName]).Name);
    }

    /// <summary>Recovers a published but unconfirmed save and allows another card to be saved.</summary>
    [Fact]
    public async Task Ruling_InterruptedAfterStoreAnswer_RecoversPendingAndSavesAnotherCard()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        await InterruptRulingSaveAsync(run, callback => run.AfterStoreAnswer = callback,
            "Interrupted after the rulings store answered.");

        var pending = Assert.Single(Require(run.Store.Open(run.RunId)).RulingSaves!);
        Assert.Equal(Cut, pending.CardId);
        Assert.Equal(AgentRulingSaveOutcome.Pending, pending.Outcome);
        Assert.Equal(pending.CardName, Assert.Single(run.Rulings.Read().Decks[RulingFixture.DeckName]).Name);

        AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling");
        Assert.Equal(pending with { Outcome = AgentRulingSaveOutcome.Unconfirmed }, Assert.Single(run.State.RulingSaves!));

        AssertOk(await run.InvokeAsync(RulingFixture.SaveInput(cardId: Land)), "ruling");

        Assert.Collection(run.State.RulingSaves!,
            recovered => Assert.Equal(pending with { Outcome = AgentRulingSaveOutcome.Unconfirmed }, recovered),
            saved =>
            {
                Assert.Equal(Land, saved.CardId);
                Assert.Equal(AgentRulingSaveOutcome.Saved, saved.Outcome);
                Assert.Contains(run.Rulings.Read().Decks[RulingFixture.DeckName], ruling => ruling.Name == saved.CardName);
            });
    }

    /// <summary>Recovers a pending record even when the interrupted write never published a ruling.</summary>
    [Fact]
    public async Task Ruling_InterruptedBeforePublish_RecoversPendingWithoutPublishingRuling()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        await InterruptRulingSaveAsync(run, callback => run.BeforeReplace = callback,
            "Interrupted before publishing the rulings file.");

        var pending = Assert.Single(Require(run.Store.Open(run.RunId)).RulingSaves!);
        Assert.Equal(Cut, pending.CardId);
        Assert.Equal(AgentRulingSaveOutcome.Pending, pending.Outcome);
        Assert.False(File.Exists(run.SnapshotPath));

        AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling");

        Assert.Equal(pending with { Outcome = AgentRulingSaveOutcome.Unconfirmed }, Assert.Single(run.State.RulingSaves!));
        Assert.False(File.Exists(run.SnapshotPath));
    }

    /// <summary>Answers list on a finalized run without changing its pending record or the rulings file.</summary>
    [Fact]
    public async Task Ruling_ListOnFinalizedRunWithPendingSave_LeavesFilesByteIdentical()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        await InterruptRulingSaveAsync(run, callback => run.AfterStoreAnswer = callback,
            "Interrupted after publishing the rulings file.");
        Require(FinishRulingTestRevision(run, run.Store));
        Assert.Equal(AgentRulingSaveOutcome.Pending, Assert.Single(run.State.RulingSaves!).Outcome);
        var originalState = File.ReadAllBytes(run.StatePath);
        var originalSnapshot = File.ReadAllBytes(run.SnapshotPath);

        var data = AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling").GetProperty("data");

        Assert.Equal(RulingFixture.CardName, Text(Assert.Single(data.GetProperty("rulings").EnumerateArray()), "cardName"));
        Assert.Equal(originalState, File.ReadAllBytes(run.StatePath));
        Assert.Equal(originalSnapshot, File.ReadAllBytes(run.SnapshotPath));
    }

    private static async Task InterruptRulingSaveAsync(RulingFixture run, Action<Action> setInterruption,
        string message)
    {
        var interruption = new InvalidOperationException(message);
        setInterruption(() => throw interruption);
        Assert.Same(interruption, await Assert.ThrowsAsync<InvalidOperationException>(
            () => run.RunHandlerAsync(RulingFixture.SaveInput())));
    }

    private static AgentRunStoreResult<AgentRunFinalization> FinishRulingTestRevision(RulingFixture run, AgentRunStore store) =>
        store.FinishRevision(run.RunId, run.InitialId, evaluation: new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Stored finish evaluation.",
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Gates = []
        });

    private static async Task<T> RaceRulingSaveAsync<T>(RulingFixture run,
        Func<AgentRunStore, AgentRunStoreResult<T>> operation, bool beforePublish) where T : class
    {
        using var releaseSave = new ManualResetEventSlim();
        var saveHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenderStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void HoldSave()
        {
            saveHeld.SetResult();
            Assert.True(releaseSave.Wait(RulingRaceTimeout), "The race did not release the save.");
        }

        if (beforePublish)
        {
            run.BeforeReplace = HoldSave;
        }
        else
        {
            run.AfterStoreAnswer = HoldSave;
        }

        var save = Task.Run(() => run.RunHandlerAsync(RulingFixture.SaveInput()));
        try
        {
            await saveHeld.Task.WaitAsync(RulingRaceTimeout);
            // Why: A real lock refusal proves contention without waiting for the retry budget to expire.
            var withoutRetries = new AgentRunStore(run.Root, new Probe(), run.Clock, retryCount: 0);
            Assert.Equal(AgentErrorCode.RunLocked, operation(withoutRetries).Error);

            var probe = new RulingVolumeProbe(_ =>
            {
                contenderStarted.TrySetResult();
                return AgentRunRootVolume.LocalFixedNtfs;
            });
            var contender = Task.Run(() => operation(new AgentRunStore(run.Root, probe, run.Clock)));
            await Task.WhenAny(contenderStarted.Task, contender).WaitAsync(RulingRaceTimeout);
            Assert.True(contenderStarted.Task.IsCompletedSuccessfully, "The contender did not reach the run-root probe.");
            releaseSave.Set();

            return Require(await contender.WaitAsync(RulingRaceTimeout));
        }
        finally
        {
            releaseSave.Set();
            Assert.IsType<AgentRulingSaveReply>(await save.WaitAsync(RulingRaceTimeout));
        }
    }
}
