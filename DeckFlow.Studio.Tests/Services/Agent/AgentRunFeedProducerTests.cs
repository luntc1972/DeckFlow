using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies feed checks against the committed run store.</summary>
public sealed class AgentRunFeedProducerTests
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Proposals sort by preview ID and decisions retain their log order and target IDs.</summary>
    [Fact]
    public void Check_StoredProposalsAndDecisions_AppendsInStableOrder()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First), Card(Second)));
        var changes = new[] { First, Second }.Select(id => new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Removes = [Card(id)]
        }).OrderByDescending(change => AgentRunStore.RevisionContentHash(change), StringComparer.Ordinal).ToArray();
        var first = run.Preview(removes: changes[0].Removes);
        var second = run.Preview(removes: changes[1].Removes);
        Assert.True(StringComparer.Ordinal.Compare(first.Id, second.Id) > 0);

        var expectedDecisions = new[] { first.Candidate.Revision.RevisionId, second.Candidate.Revision.RevisionId };
        var state = run.Reject(first.Id, "Decline first proposal.");
        Assert.NotEqual(state.Decisions[0].CurrentRevisionId, state.Decisions[0].RevisionId);
        run.Reject(second.Id, "Decline second proposal.");

        var ledger = new AgentRunFeedLedger();
        var cursor = Start(ledger, run.RunGuid);
        var check = new AgentRunFeedProducer(run.CreateReader(), ledger).Check(run.RunGuid);

        Assert.Equal(AgentRunReadStatus.Ok, check.Status);
        var events = ledger.Read(run.RunGuid, cursor).Events;
        Assert.Equal(new long[] { 1, 2, 3, 4 }, events.Select(entry => entry.Sequence));
        Assert.Collection(events,
            entry => AssertProposal(entry, second.Id),
            entry => AssertProposal(entry, first.Id),
            entry => AssertDecision(entry, expectedDecisions[0]),
            entry => AssertDecision(entry, expectedDecisions[1]));
    }

    /// <summary>Finishing a run adds a single decision, even when checked again.</summary>
    [Fact]
    public void Check_FinishedRun_AppendsOneDecisionEvent()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        var ledger = new AgentRunFeedLedger();
        var producer = new AgentRunFeedProducer(run.CreateReader(), ledger);
        var cursor = Start(ledger, run.RunGuid);
        Assert.False(producer.Check(run.RunGuid).IsFinished);

        run.Finish();

        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Finish, decision.Operation);
        var first = producer.Check(run.RunGuid);
        var second = producer.Check(run.RunGuid);
        Assert.Equal(AgentRunReadStatus.Ok, first.Status);
        Assert.Equal(AgentRunReadStatus.Ok, second.Status);
        Assert.True(first.IsFinished);
        Assert.True(second.IsFinished);
        AssertDecision(Assert.Single(ledger.Read(run.RunGuid, cursor).Events), decision.RevisionId);
    }

    /// <summary>A changed artifact appends another event for the same preview ID.</summary>
    [Fact]
    public void Check_ReevaluatedProposal_AppendsNewEvent()
    {
        using var run = CreateTuneRun();
        var proposal = StorePreAttachmentProposal(run);
        var ledger = new AgentRunFeedLedger();
        var producer = new AgentRunFeedProducer(run.CreateReader(), ledger);
        var cursor = Start(ledger, run.RunGuid);

        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        var initialPage = ledger.Read(run.RunGuid, cursor);
        AssertProposal(Assert.Single(initialPage.Events), proposal.Id);

        var decision = ApplyAndVerifyNewHash(run, proposal);

        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        var events = ledger.Read(run.RunGuid, cursor with { Sequence = initialPage.LatestSequence }).Events;
        Assert.Collection(events,
            entry => AssertProposal(entry, proposal.Id),
            entry => AssertDecision(entry, decision.RevisionId));
    }

    /// <summary>A version replaced before the first check is absent from the feed.</summary>
    [Fact]
    public void Check_ReevaluatedBetweenChecks_AppendsOnlyTheCurrentVersion()
    {
        using var run = CreateTuneRun();
        var proposal = StorePreAttachmentProposal(run);
        var ledger = new AgentRunFeedLedger();
        var producer = new AgentRunFeedProducer(run.CreateReader(), ledger);
        var cursor = Start(ledger, run.RunGuid);

        var decision = ApplyAndVerifyNewHash(run, proposal);

        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        Assert.Collection(ledger.Read(run.RunGuid, cursor).Events,
            entry => AssertProposal(entry, proposal.Id),
            entry => AssertDecision(entry, decision.RevisionId));
    }

    /// <summary>An unchanged run keeps its feed position and reports the latest read metadata.</summary>
    [Fact]
    public void Check_NothingNew_AppendsNothing()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var proposal = run.Preview(removes: [Card(First)]);
        var reader = run.CreateReader();
        var ledger = new AgentRunFeedLedger();
        var producer = new AgentRunFeedProducer(reader, ledger);
        var cursor = Start(ledger, run.RunGuid);
        var firstCheck = producer.Check(run.RunGuid);
        var before = ledger.Read(run.RunGuid, cursor);
        AssertProposal(Assert.Single(before.Events), proposal.Id);
        run.AdvanceClock();
        var read = reader.ReadRun(run.RunGuid);

        var check = producer.Check(run.RunGuid);

        Assert.Equal(AgentRunReadStatus.Ok, read.Status);
        Assert.Equal(read.Status, check.Status);
        Assert.Equal(read.ReadAt, check.ReadAt);
        Assert.NotEqual(firstCheck.ReadAt, check.ReadAt);
        Assert.Equal(Assert.IsType<AgentRunState>(read.Value).CurrentRevisionId, check.CurrentRevisionId);
        Assert.False(check.IsFinished);
        var after = ledger.Read(run.RunGuid, cursor with { Sequence = before.LatestSequence });
        Assert.Equal(before.LatestSequence, after.LatestSequence);
        Assert.Empty(after.Events);
    }

    /// <summary>A missing preview dictionary does not hide recorded decisions.</summary>
    [Fact]
    public void Check_NullPreviewList_AppendsTheDecisions()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        run.Finish();
        var state = run.State;
        WriteState(run, state with { RevisionPreviews = null! });
        var ledger = new AgentRunFeedLedger();
        var cursor = Start(ledger, run.RunGuid);

        var check = new AgentRunFeedProducer(run.CreateReader(), ledger).Check(run.RunGuid);

        Assert.Equal(AgentRunReadStatus.Ok, check.Status);
        AssertDecision(Assert.Single(ledger.Read(run.RunGuid, cursor).Events), state.Decisions[0].RevisionId);
    }

    /// <summary>A readable state without decisions still contributes valid previews.</summary>
    [Fact]
    public void Check_NullDecisionList_AppendsThePreviews()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        var reader = run.CreateReader();
        var read = reader.ReadRun(run.RunGuid);
        var state = Assert.IsType<AgentRunState>(read.Value);
        var previews = new Dictionary<string, string>(state.RevisionPreviews) { ["missing-hash"] = null! };
        var ledger = new AgentRunFeedLedger();
        var cursor = Start(ledger, run.RunGuid);

        // The store reader currently rejects a null decision list during its validation.
        var check = new AgentRunFeedProducer(reader, ledger).Check(run.RunGuid,
            read with { Value = state with { Decisions = null!, RevisionPreviews = previews } });

        Assert.Equal(AgentRunReadStatus.Ok, check.Status);
        AssertProposal(Assert.Single(ledger.Read(run.RunGuid, cursor).Events), preview.Id);
    }

    /// <summary>Restoring a decision in the first slot leaves the second slot's feed key intact.</summary>
    [Fact]
    public void Check_NullDecisionElement_KeepsTheKeysOfTheOthers()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        var store = OpenWriter(run);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Assert.Null(store.Reject(run.RunId, first).Error);
        Assert.Null(store.Reject(run.RunId, second).Error);
        var state = run.State;
        WriteState(run, state with { Decisions = [null!, state.Decisions[1]] });
        var ledger = new AgentRunFeedLedger();
        var producer = new AgentRunFeedProducer(run.CreateReader(), ledger);
        var cursor = Start(ledger, run.RunGuid);

        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        AssertDecision(Assert.Single(ledger.Read(run.RunGuid, cursor).Events), second);

        WriteState(run, state);
        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        Assert.Collection(ledger.Read(run.RunGuid, cursor).Events,
            entry => AssertDecision(entry, second),
            entry => AssertDecision(entry, first));
    }

    /// <summary>Apply and Finish contribute separate decision events for the same revision.</summary>
    [Fact]
    public void Check_FinishAfterApplyOfTheSameRevision_AppendsBothEvents()
    {
        using var run = CreateTuneRun();
        var preview = StorePreAttachmentProposal(run);
        var applied = ApplyAndVerifyNewHash(run, preview);
        var ledger = new AgentRunFeedLedger();
        var producer = new AgentRunFeedProducer(run.CreateReader(), ledger);
        var cursor = Start(ledger, run.RunGuid);
        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);

        Assert.Null(OpenWriter(run).Finish(run.RunId, applied.RevisionId).Error);

        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        var finished = run.State.Decisions[1];
        Assert.Equal(AgentOperation.Finish, finished.Operation);
        Assert.Equal(applied.RevisionId, finished.RevisionId);
        Assert.Collection(ledger.Read(run.RunGuid, cursor).Events.Where(entry => entry.Kind == AgentRunFeedEventKind.DecisionRecorded),
            entry => AssertDecision(entry, applied.RevisionId),
            entry => AssertDecision(entry, applied.RevisionId));
    }

    /// <summary>The root provider and both scopes share one ledger through either service type.</summary>
    [Fact]
    public void Registration_FeedAndLedger_AreOneSingleton()
    {
        using var provider = new ServiceCollection().AddAgentWorkbench().BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var ledger = provider.GetRequiredService<AgentRunFeedLedger>();

        Assert.Same(ledger, provider.GetRequiredService<IAgentRunFeed>());
        Assert.Same(ledger, first.ServiceProvider.GetRequiredService<AgentRunFeedLedger>());
        Assert.Same(ledger, first.ServiceProvider.GetRequiredService<IAgentRunFeed>());
        Assert.Same(ledger, second.ServiceProvider.GetRequiredService<AgentRunFeedLedger>());
        Assert.Same(ledger, second.ServiceProvider.GetRequiredService<IAgentRunFeed>());
    }

    /// <summary>A damaged committed state reports an unreadable run and produces no event.</summary>
    [Fact]
    public void Check_UnreadableRun_ReportsStatusAndAppendsNothing()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        File.WriteAllText(Path.Combine(run.RunDirectory, AgentRunStore.StateFileName), "{");
        var reader = new AgentRunStoreReader(run.Root, new Probe(), new FixedClock(run.Initial.CreatedAt), retryCount: 0);
        var ledger = new AgentRunFeedLedger();
        var cursor = Start(ledger, run.RunGuid);
        var read = reader.ReadRun(run.RunGuid);

        var check = new AgentRunFeedProducer(reader, ledger).Check(run.RunGuid);

        Assert.Equal(AgentRunReadStatus.Unreadable, read.Status);
        Assert.Equal(read.Status, check.Status);
        Assert.Equal(read.ReadAt, check.ReadAt);
        Assert.Null(check.CurrentRevisionId);
        Assert.False(check.IsFinished);
        var page = ledger.Read(run.RunGuid, cursor);
        Assert.Equal(0L, page.LatestSequence);
        Assert.Empty(page.Events);
    }

    /// <summary>The real reader observes a decision during a series of successful commits.</summary>
    [Fact]
    public async Task Check_DuringStoreWrites_DoesNotFailAnyWrite()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        using var observedInterior = new ManualResetEventSlim();
        using var writerFinished = new ManualResetEventSlim();
        var store = OpenWriter(run);
        var reader = new AgentRunStoreReader(run.Root, new Probe(), TimeProvider.System, retryCount: 0);
        var ledger = new AgentRunFeedLedger();
        var producer = new AgentRunFeedProducer(reader, ledger);
        var cursor = Start(ledger, run.RunGuid);
        var revisions = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToArray();
        const int interiorIndex = 12;

        var writer = Task.Run(() =>
        {
            try
            {
                for (var index = 0; index < revisions.Length; index++)
                {
                    Assert.Null(store.Reject(run.RunId, revisions[index]).Error);
                    if (index == interiorIndex)
                    {
                        Assert.True(observedInterior.Wait(HandshakeTimeout), "No check published the interior decision.");
                    }
                }
            }
            finally
            {
                writerFinished.Set();
            }
        });
        var checker = Task.Run(() =>
        {
            while (!writerFinished.IsSet)
            {
                if (producer.Check(run.RunGuid).Status == AgentRunReadStatus.Ok &&
                    ledger.Read(run.RunGuid, cursor).Events.Any(entry =>
                        entry.Kind == AgentRunFeedEventKind.DecisionRecorded && entry.RevisionId == revisions[interiorIndex]))
                {
                    observedInterior.Set();
                }
            }
        });

        await Task.WhenAll(writer, checker);

        Assert.True(observedInterior.IsSet);
        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        Assert.Equal(revisions, ledger.Read(run.RunGuid, cursor).Events.Select(entry => entry.RevisionId!.Value));
    }

    /// <summary>A commit can replace the state file while the reader has its prior version open.</summary>
    [Fact]
    public async Task Check_CommitWhileStateFileIsOpen_BothSucceed()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        using var releaseReader = new ManualResetEventSlim();
        var stateOpened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = OpenWriter(run);
        var ledger = new AgentRunFeedLedger();
        var cursor = Start(ledger, run.RunGuid);
        var firstStateRead = true;
        var reader = new AgentRunStoreReader(run.Root, new Probe(), TimeProvider.System, path =>
        {
            if (!firstStateRead || Path.GetFileName(path) != AgentRunStore.StateFileName)
            {
                return AgentRunStore.ReadSharedBytes(path);
            }

            firstStateRead = false;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stateOpened.SetResult(true);
            Assert.True(releaseReader.Wait(HandshakeTimeout), "The writer did not release the state read.");
            using var bytes = new MemoryStream();
            file.CopyTo(bytes);
            return bytes.ToArray();
        }, retryCount: 0);
        var producer = new AgentRunFeedProducer(reader, ledger);
        var revisionId = Guid.NewGuid();
        var checking = Task.Run(() => producer.Check(run.RunGuid));
        try
        {
            await stateOpened.Task.WaitAsync(HandshakeTimeout);
            Assert.Null(store.Reject(run.RunId, revisionId).Error);
        }
        finally
        {
            releaseReader.Set();
            await checking;
        }

        Assert.Equal(AgentRunReadStatus.Ok, (await checking).Status);
        Assert.Empty(ledger.Read(run.RunGuid, cursor).Events);
        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        AssertDecision(Assert.Single(ledger.Read(run.RunGuid, cursor).Events), revisionId);
    }

    /// <summary>A check completes during exclusive ownership of the run lock.</summary>
    [Fact]
    public async Task Check_WhileRunLockIsHeld_StillReads()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        var producer = new AgentRunFeedProducer(run.CreateReader(), new AgentRunFeedLedger());
        using var runLock = new FileStream(Path.Combine(run.RunDirectory, "run.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var check = await Task.Run(() => producer.Check(run.RunGuid)).WaitAsync(HandshakeTimeout);

        Assert.Equal(AgentRunReadStatus.Ok, check.Status);
        Assert.Equal(run.Initial.RevisionId, check.CurrentRevisionId);
    }

    private static AgentRunFeedCursor Start(IAgentRunFeed feed, Guid runId)
    {
        var page = feed.Read(runId, null);
        return new() { Epoch = page.Epoch, Sequence = page.LatestSequence };
    }

    private static void AssertProposal(AgentRunFeedEvent entry, string previewId)
    {
        Assert.Equal(AgentRunFeedEventKind.ProposalStored, entry.Kind);
        Assert.Equal(previewId, entry.PreviewId);
        Assert.Null(entry.RevisionId);
    }

    private static void AssertDecision(AgentRunFeedEvent entry, Guid revisionId)
    {
        Assert.Equal(AgentRunFeedEventKind.DecisionRecorded, entry.Kind);
        Assert.Null(entry.PreviewId);
        Assert.Equal(revisionId, entry.RevisionId);
    }

    private static AgentRunReaderFixture CreateTuneRun() =>
        new(Deck(100, Card(Second)), AgentMode.Tune, constraints: new AgentConstraints
        {
            RequiredPackages = [new() { Id = "required-package", Cards = [Card(First)], RequiresSpellbookEvidence = false }]
        });

    private static AgentRevisionPreview StorePreAttachmentProposal(AgentRunReaderFixture run)
    {
        // Seed a persisted proposal from before required-package evidence was part of evaluation.
        var store = OpenWriter(run);
        var reservation = store.Reserve(run.RunId, AgentOperation.Preview);
        Assert.Null(reservation.Error);
        var reserved = Assert.IsType<AgentReservation>(reservation.Value);
        var changes = new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Removes = [Card(Second)],
            Adds = [Card(First)]
        };
        AgentCardQuantity[] entries = [.. run.Initial.Entries.Where(card => card.CardId != Second), Card(First)];
        var baseline = new AgentEvaluationRevision
        {
            Revision = run.Initial,
            Validation = new()
            {
                Status = AgentDeckValidationStatus.Pass,
                TotalCardCount = 100,
                Failures = [],
                Unknowns = []
            }
        };
        var proposal = new AgentRevisionPreview
        {
            Id = AgentRunStore.RevisionContentHash(changes),
            Changes = changes,
            Baseline = baseline,
            Candidate = baseline with
            {
                Revision = run.Initial with
                {
                    RevisionId = reserved.ReservationId,
                    BaseRevisionId = run.Initial.RevisionId,
                    Entries = entries,
                    DeckHash = AgentRunStore.RevisionContentHash(entries)
                }
            },
            Evaluation = new()
            {
                Decision = AgentEvaluationDecision.ExplorationOnly,
                Reason = "No measured improvement or supported qualitative benefit was found.",
                Gates = []
            }
        };
        var saved = store.SaveRevisionPreview(run.RunId, proposal, reserved.ReservationId);
        Assert.Null(saved.Error);
        return Assert.IsType<AgentRevisionPreview>(saved.Value);
    }

    private static AgentRunDecision ApplyAndVerifyNewHash(AgentRunReaderFixture run, AgentRevisionPreview preview)
    {
        var before = run.State;
        Assert.Empty(before.Decisions);

        var after = run.Apply(preview);

        Assert.NotEqual(before.RevisionPreviews[preview.Id], after.RevisionPreviews[preview.Id]);
        var decision = Assert.Single(after.Decisions);
        Assert.Equal(AgentOperation.Apply, decision.Operation);
        Assert.Contains("Required package 'required-package'", decision.Rationale);
        return decision;
    }

    private static void WriteState(AgentRunReaderFixture run, AgentRunState state)
    {
        var payload = JsonSerializer.SerializeToElement(state, AgentRunStore.JsonOptions);
        var sha256 = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        File.WriteAllBytes(Path.Combine(run.RunDirectory, AgentRunStore.StateFileName),
            JsonSerializer.SerializeToUtf8Bytes(new { sha256, payload }));
    }

    private static AgentRunStore OpenWriter(AgentRunReaderFixture run) =>
        new(run.Root, new Probe(), new FixedClock(run.Initial.CreatedAt), retryCount: 0);

    private sealed class Probe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
