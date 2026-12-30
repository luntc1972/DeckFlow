using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies when a preview replay refreshes producer-measured goals.</summary>
public sealed class AgentGoalEvidenceReplayTests
{
    /// <summary>Checks that outdated evidence triggers one measurement and one reservation.</summary>
    [Fact]
    public async Task PreviewAsync_KnownGoalWithOutdatedEvidence_RemeasuresOnce()
    {
        using var run = CreateRun();
        var producer = new AgentGoalEvidenceProducerFixture { HasOutdatedEvidence = true };
        var first = Value(await PreviewAsync(run, producer));
        Assert.Equal(AgentGoalEvaluationStatus.Improved, Assert.Single(first.Evaluation.Goals).Status);
        var reservations = MeasurementReservations(run);

        var replayed = Value(await PreviewAsync(run, producer));

        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal(2, producer.Calls);
        Assert.Equal(1, producer.OutdatedEvidenceCalls);
        Assert.Equal(reservations + 1, MeasurementReservations(run));
    }

    /// <summary>Checks that a known goal with current evidence reuses the stored preview.</summary>
    [Fact]
    public async Task PreviewAsync_KnownGoalWithCurrentEvidence_ReturnsStoredPreviewWithoutReservation()
    {
        using var run = CreateRun();
        var producer = new AgentGoalEvidenceProducerFixture();
        var first = Value(await PreviewAsync(run, producer));
        var goal = Assert.Single(first.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Improved, goal.Status);
        var reservations = MeasurementReservations(run);

        var replayed = Value(await PreviewAsync(run, producer));

        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal(first.Baseline.Revision.RevisionId, replayed.Baseline.Revision.RevisionId);
        Assert.Equal(first.Candidate.Revision.RevisionId, replayed.Candidate.Revision.RevisionId);
        var replayedGoal = Assert.Single(replayed.Evaluation.Goals);
        Assert.Equal(goal.Status, replayedGoal.Status);
        Assert.Equal<Guid>(goal.EvidenceIds, replayedGoal.EvidenceIds);
        Assert.Equal(1, producer.Calls);
        Assert.Equal(1, producer.OutdatedEvidenceCalls);
        Assert.Equal(reservations, MeasurementReservations(run));
    }

    /// <summary>Checks that a finalized run reuses a known-goal preview without checking evidence freshness.</summary>
    [Fact]
    public async Task PreviewAsync_FinalizedRunWithOutdatedEvidence_ReturnsStoredPreviewWithoutReservation()
    {
        using var run = CreateRun();
        var producer = new AgentGoalEvidenceProducerFixture { HasOutdatedEvidence = true };
        var first = Value(await PreviewAsync(run, producer));
        Assert.Equal(AgentGoalEvaluationStatus.Improved, Assert.Single(first.Evaluation.Goals).Status);
        Value(run.Store.FinishRevision(run.RunId, run.Initial.RevisionId, evaluation: new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Stored finish evaluation.",
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Gates = []
        }));
        var reservations = MeasurementReservations(run);

        var replayed = Value(await PreviewAsync(run, producer));

        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal(0, producer.OutdatedEvidenceCalls);
        Assert.Equal(1, producer.Calls);
        Assert.Equal(reservations, MeasurementReservations(run));
    }

    /// <summary>Checks that an unknown goal retries without asking about evidence freshness.</summary>
    [Fact]
    public async Task PreviewAsync_UnknownGoal_RemeasuresWithoutCheckingEvidence()
    {
        using var run = CreateRun();
        var producer = new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true };
        var first = Value(await PreviewAsync(run, producer));
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(first.Evaluation.Goals).Status);

        var replayed = Value(await PreviewAsync(run, producer));

        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal(AgentGoalEvaluationStatus.Improved, Assert.Single(replayed.Evaluation.Goals).Status);
        Assert.Equal(2, producer.Calls);
        Assert.Equal(0, producer.OutdatedEvidenceCalls);
    }

    /// <summary>Checks that initial preview and import measurements bypass the freshness question.</summary>
    [Fact]
    public async Task MeasurePairAsync_NewPreviewAndImport_MeasuresWithoutCheckingEvidence()
    {
        using var previewRun = CreateRun();
        using var importRun = CreateRun(AgentMode.Analyze);
        var producer = new AgentGoalEvidenceProducerFixture { HasOutdatedEvidence = true };

        Value(await PreviewAsync(previewRun, producer));
        Assert.Equal(1, producer.Calls);
        Assert.Equal(0, producer.OutdatedEvidenceCalls);

        var imported = Value(importRun.Store.ImportAnalyzeVersion(
            importRun.RunId, Deck(100, Card(Id(4))), importRun.Catalog.Names));
        Value(await importRun.WorkflowWithGoalEvidence(producer).MeasureImportAsync(importRun.RunId, imported.RevisionId));
        Assert.Equal(2, producer.Calls);
        Assert.Equal(0, producer.OutdatedEvidenceCalls);
    }

    /// <summary>Checks that a replay based on a superseded revision bypasses the freshness question.</summary>
    [Fact]
    public async Task PreviewAsync_StaleBaseline_DoesNotCheckEvidence()
    {
        using var run = CreateRun();
        var producer = new AgentGoalEvidenceProducerFixture { HasOutdatedEvidence = true };
        var first = Value(await PreviewAsync(run, producer));
        var winner = Value(await PreviewAsync(run, producer, addition: Id(5)));
        Assert.Equal(winner.Candidate.Revision.RevisionId, run.Apply(winner).CurrentRevisionId);
        var reservations = MeasurementReservations(run);

        var replayed = Value(await PreviewAsync(run, producer));

        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal(2, producer.Calls);
        Assert.Equal(0, producer.OutdatedEvidenceCalls);
        Assert.Equal(reservations, MeasurementReservations(run));
    }

    /// <summary>Checks that omissions retain the prior count while each outdated replay reserves a measurement.</summary>
    [Fact]
    public async Task PreviewAsync_TwoOutdatedReplaysOmit_RetainsCountUntilSuccessfulReplay()
    {
        using var run = CreateRun();
        decimal candidateCount = 2;
        var producer = new AgentGoalEvidenceProducerFixture
        {
            HasOutdatedEvidence = true,
            OmitOnCalls = [2, 3],
            MeasureValue = revision => revision.RevisionId == run.Initial.RevisionId ? 1 : candidateCount
        };
        var first = Value(await PreviewAsync(run, producer));
        var candidateId = first.Candidate.Revision.RevisionId;
        var reservations = MeasurementReservations(run);
        Assert.Equal(2m, StoredCandidateCount());
        candidateCount = 3;

        for (var replay = 1; replay <= 2; replay++)
        {
            Assert.Equal(first.Id, Value(await PreviewAsync(run, producer)).Id);
            Assert.Equal(replay + 1, producer.Calls);
            Assert.Equal(replay, producer.OutdatedEvidenceCalls);
            Assert.Equal(reservations + replay, MeasurementReservations(run));
            Assert.Equal(AgentGoalEvidenceProducerFixture.Omission, run.State.GoalMeasurements[candidateId][0].OmissionReason);
            Assert.Equal(2m, StoredCandidateCount());
        }

        Assert.Equal(first.Id, Value(await PreviewAsync(run, producer)).Id);
        Assert.Equal(4, producer.Calls);
        Assert.Equal(3, producer.OutdatedEvidenceCalls);
        Assert.Equal(reservations + 3, MeasurementReservations(run));
        Assert.Null(run.State.GoalMeasurements[candidateId][0].OmissionReason);
        Assert.Equal(3m, StoredCandidateCount());

        producer.HasOutdatedEvidence = false;
        Assert.Equal(first.Id, Value(await PreviewAsync(run, producer)).Id);
        Assert.Equal(4, producer.Calls);
        Assert.Equal(4, producer.OutdatedEvidenceCalls);
        Assert.Equal(reservations + 3, MeasurementReservations(run));
        Assert.Equal(3m, StoredCandidateCount());

        decimal? StoredCandidateCount() => run.State.GoalMeasurements[candidateId][0].Evidence!.Result!.Value;
    }

    private static AgentWorkflowFixture CreateRun(AgentMode mode = AgentMode.Tune) =>
        new(Request(mode, Deck(100)) with
        {
            Goals = [new AgentGoal { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = "draw" }]
        });

    private static int MeasurementReservations(AgentWorkflowFixture run) =>
        run.State.Reservations.Count(reservation => reservation.GoalMeasurementTarget is not null);

    private static Task<AgentRunStoreResult<AgentRevisionPreview>> PreviewAsync(
        AgentWorkflowFixture run, AgentGoalEvidenceProducerFixture producer, Guid? addition = null) =>
        run.WorkflowWithGoalEvidence(producer).PreviewAsync(run.RunId, new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(addition ?? Id(4))],
            Removes = [Card(Island)]
        }, baselineEvidence: null, rationale: null, resolveCards: null, CancellationToken.None);
}
