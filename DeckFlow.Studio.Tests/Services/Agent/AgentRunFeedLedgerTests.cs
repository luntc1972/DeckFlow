using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentRunFeedLedgerTests
{
    [Fact]
    public void Append_SameEntriesTwice_KeepsSequences()
    {
        var ledger = new AgentRunFeedLedger();
        var runId = Guid.NewGuid();
        var cursor = FromStart(ledger, runId);
        AgentRunFeedEntry[] entries = [Proposal("preview-a"), Proposal("preview-b")];

        ledger.Append(runId, entries);
        var first = ledger.Read(runId, cursor);
        ledger.Append(runId, entries);
        var second = ledger.Read(runId, cursor);

        Assert.Equal(2L, first.LatestSequence);
        Assert.Equal(first.LatestSequence, second.LatestSequence);
        Assert.Equal(first.Events.ToArray(), second.Events.ToArray());
        Assert.Equal(new[] { 1L, 2L }, second.Events.Select(item => item.Sequence));
    }

    [Fact]
    public async Task Append_TwoProducersInParallel_AssignsEachSequenceOnce()
    {
        var ledger = new AgentRunFeedLedger();
        var runId = Guid.NewGuid();
        var cursor = FromStart(ledger, runId);
        const int producerCount = 8;
        const int batchesPerProducer = 64;
        const int entriesPerBatch = 64;
        const int expectedCount = producerCount * batchesPerProducer * entriesPerBatch;
        using var start = new Barrier(producerCount);

        var producers = Enumerable.Range(0, producerCount).Select(producer =>
        {
            var batches = Enumerable.Range(0, batchesPerProducer).Select(batch =>
                Enumerable.Range(0, entriesPerBatch)
                    .Select(index => Proposal($"preview-{producer}-{batch}-{index}")).ToArray()).ToArray();

            return Task.Factory.StartNew(() =>
            {
                try
                {
                    foreach (var entries in batches)
                    {
                        start.SignalAndWait();
                        ledger.Append(runId, entries);
                    }
                }
                finally
                {
                    start.RemoveParticipant();
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }).ToArray();
        await Task.WhenAll(producers);

        var page = ledger.Read(runId, cursor);
        Assert.Equal((long)expectedCount, page.LatestSequence);
        Assert.Equal(Enumerable.Range(1, expectedCount).Select(sequence => (long)sequence),
            page.Events.Select(item => item.Sequence));
        Assert.Equal(expectedCount, page.Events.Select(item => item.PreviewId).Distinct().Count());
    }

    [Fact]
    public void Append_EntryFromAnotherProducer_IsReadInOrder()
    {
        var ledger = new AgentRunFeedLedger();
        IAgentRunFeed feed = ledger;
        var runId = Guid.NewGuid();
        var cursor = FromStart(feed, runId);
        var revisionId = Guid.NewGuid();

        ledger.Append(runId, [Proposal("preview-a")]);
        ledger.Append(runId, [new("external:decision:0", AgentRunFeedEventKind.DecisionRecorded, null, revisionId)]);

        var page = feed.Read(runId, cursor);
        Assert.Collection(page.Events,
            proposal =>
            {
                Assert.Equal(1L, proposal.Sequence);
                Assert.Equal(AgentRunFeedEventKind.ProposalStored, proposal.Kind);
                Assert.Equal("preview-a", proposal.PreviewId);
                Assert.Null(proposal.RevisionId);
            },
            decision =>
            {
                Assert.Equal(2L, decision.Sequence);
                Assert.Equal(AgentRunFeedEventKind.DecisionRecorded, decision.Kind);
                Assert.Null(decision.PreviewId);
                Assert.Equal<Guid?>(revisionId, decision.RevisionId);
            });
    }

    [Fact]
    public void Read_NullCursor_ReturnsLatestSequenceWithoutEvents()
    {
        var ledger = new AgentRunFeedLedger();
        var runId = Guid.NewGuid();
        ledger.Append(runId, [Proposal("preview-a"), Proposal("preview-b")]);

        var page = ledger.Read(runId, null);

        Assert.Equal(2L, page.LatestSequence);
        Assert.False(page.ResyncRequired);
        Assert.Empty(page.Events);
    }

    [Fact]
    public void Read_CursorOfSameEpoch_ReturnsOnlyLaterEvents()
    {
        var ledger = new AgentRunFeedLedger();
        var runId = Guid.NewGuid();
        ledger.Append(runId, [Proposal("preview-a")]);
        var baseline = ledger.Read(runId, null);
        ledger.Append(runId, [Proposal("preview-b"), Proposal("preview-c")]);

        var page = ledger.Read(runId, new AgentRunFeedCursor
        {
            Epoch = baseline.Epoch,
            Sequence = baseline.LatestSequence
        });

        Assert.False(page.ResyncRequired);
        Assert.Equal(baseline.Epoch, page.Epoch);
        Assert.Equal(3L, page.LatestSequence);
        Assert.Equal(new[] { 2L, 3L }, page.Events.Select(item => item.Sequence));
    }

    [Fact]
    public void Read_CursorAtLatestSequence_ReturnsNoEvents()
    {
        var ledger = new AgentRunFeedLedger();
        var runId = Guid.NewGuid();
        ledger.Append(runId, [Proposal("preview-a")]);
        var baseline = ledger.Read(runId, null);

        var page = ledger.Read(runId, new AgentRunFeedCursor
        {
            Epoch = baseline.Epoch,
            Sequence = baseline.LatestSequence
        });

        Assert.False(page.ResyncRequired);
        Assert.Empty(page.Events);
    }

    [Theory]
    [InlineData(true, 0L)]
    [InlineData(false, 2L)]
    public void Read_OtherEpochOrFutureSequence_RequiresResync(bool useOtherEpoch, long sequence)
    {
        var ledger = new AgentRunFeedLedger();
        var runId = Guid.NewGuid();
        ledger.Append(runId, [Proposal("preview-a")]);
        var baseline = ledger.Read(runId, null);

        var page = ledger.Read(runId, new AgentRunFeedCursor
        {
            Epoch = useOtherEpoch ? Guid.Empty : baseline.Epoch,
            Sequence = sequence
        });

        Assert.True(page.ResyncRequired);
        Assert.Equal(baseline.Epoch, page.Epoch);
        Assert.Equal(1L, page.LatestSequence);
        Assert.Empty(page.Events);
    }

    [Fact]
    public void Read_TwoRuns_KeepSeparateSequences()
    {
        var ledger = new AgentRunFeedLedger();
        var firstRun = Guid.NewGuid();
        var secondRun = Guid.NewGuid();
        var cursor = FromStart(ledger, firstRun);
        ledger.Append(firstRun, [Proposal("preview-a"), Proposal("preview-b")]);
        ledger.Append(secondRun, [Proposal("preview-a")]);

        var first = ledger.Read(firstRun, cursor);
        var second = ledger.Read(secondRun, cursor);

        Assert.Equal(first.Epoch, second.Epoch);
        Assert.Equal(2L, first.LatestSequence);
        Assert.Equal(1L, second.LatestSequence);
        Assert.Equal(new[] { 1L, 2L }, first.Events.Select(item => item.Sequence));
        Assert.Equal(1L, Assert.Single(second.Events).Sequence);
    }

    [Fact]
    public void Read_UnknownRun_ReturnsSequenceZero()
    {
        var ledger = new AgentRunFeedLedger();
        var runId = Guid.NewGuid();
        var baseline = ledger.Read(runId, null);
        var page = ledger.Read(runId, FromStart(ledger, runId));

        Assert.Equal(0L, baseline.LatestSequence);
        Assert.Equal(0L, page.LatestSequence);
        Assert.False(page.ResyncRequired);
        Assert.Empty(page.Events);
    }

    private static AgentRunFeedCursor FromStart(IAgentRunFeed feed, Guid runId) =>
        new() { Epoch = feed.Read(runId, null).Epoch, Sequence = 0 };

    private static AgentRunFeedEntry Proposal(string previewId) =>
        new($"proposal:{previewId}:hash", AgentRunFeedEventKind.ProposalStored, previewId, null);
}
