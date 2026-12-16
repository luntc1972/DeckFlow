using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentGoalEvidenceTests
{
    [Fact]
    public async Task Preview_WithProducer_StoresBaselineAndCandidate()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var producer = new AgentGoalEvidenceProducerFixture();
        var preview = Value(await PreviewAsync(run, producer));

        run.Reopen();
        var state = run.State;
        var baseline = preview.Baseline.Revision;
        var candidate = preview.Candidate.Revision;
        var before = Assert.IsType<AgentEvidence<AgentGoalObservation>>(state.GoalMeasurements[baseline.RevisionId][0].Evidence);
        var after = Assert.IsType<AgentEvidence<AgentGoalObservation>>(state.GoalMeasurements[candidate.RevisionId][0].Evidence);
        var request = EvaluationRequest(run, preview);

        Assert.Equal("goal-role-count", after.Tool);
        Assert.Equal("local", after.Fingerprint.Source);
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, baseline, before));
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, candidate, after));
        Assert.Null(AgentEvaluationEvidence.Compare(before, after));
        Assert.Equal(AgentGoalEvaluationStatus.Improved, Assert.Single(preview.Evaluation.Goals).Status);
    }

    [Fact]
    public void Preview_NoProducer_BehaviorUnchanged()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var preview = run.Preview([Card(Id(4))], [Card(Island)]);

        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(preview.Evaluation.Goals).Status);
        Assert.Empty(run.State.GoalMeasurements);
        Assert.Equal(0, run.State.GetChargedCost().Observations);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    [Fact]
    public async Task Preview_CallerEvidence_WinsOverProduced()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var producer = new AgentGoalEvidenceProducerFixture();
        var baseline = AgentGoalEvidenceProducerFixture.Evidence(run.Spec, run.Initial, 0, 2);
        var caller = CallerEvidence(baseline);
        var preview = Value(await PreviewAsync(run, producer, caller));
        Assert.Equal(baseline.EvidenceId, preview.Baseline.GoalEvidence[0].EvidenceId);
        Assert.Equal(AgentGoalEvaluationStatus.Neutral, Assert.Single(preview.Evaluation.Goals).Status);

        var candidate = AgentGoalEvidenceProducerFixture.Evidence(run.Spec, preview.Candidate.Revision, 0, 3);
        var evaluated = run.Evaluate(preview, caller, CallerEvidence(candidate));
        Assert.Equal(baseline.EvidenceId, evaluated.Baseline.GoalEvidence[0].EvidenceId);
        Assert.Equal(candidate.EvidenceId, evaluated.Candidate.GoalEvidence[0].EvidenceId);
        Assert.Equal(AgentGoalEvaluationStatus.Improved, Assert.Single(evaluated.Evaluation.Goals).Status);
        Assert.NotEqual(candidate.EvidenceId, run.State.GoalMeasurements[candidate.DeckRevisionId][0].Evidence!.EvidenceId);
    }

    [Fact]
    public async Task Preview_OneMeasurement_OneObservation()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount(), new AgentGoal
        {
            Kind = AgentGoalKind.Castability,
            Unit = AgentGoalUnit.PercentagePoints
        }));
        var producer = new AgentGoalEvidenceProducerFixture();
        var preview = Value(await PreviewAsync(run, producer));

        Assert.Equal(1, producer.Calls);
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
        Assert.Equal("goal-castability", preview.Candidate.GoalEvidence[1].Tool);
        Assert.All(preview.Evaluation.Goals, goal => Assert.Equal(AgentGoalEvaluationStatus.Improved, goal.Status));
    }

    [Fact]
    public async Task Preview_ObservationsExhausted_SucceedsGoalsUnknown()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var limit = run.Spec.Authorization.Budget.Limits.Observations;
        for (var index = 0; index < limit; index++)
        {
            var reservation = Value(run.Store.Reserve(run.RunId, AgentOperation.Observe));
            Value(run.Store.Complete(run.RunId, reservation.ReservationId, AgentReservationStatus.Failed));
        }

        var producer = new AgentGoalEvidenceProducerFixture();
        var preview = Value(await PreviewAsync(run, producer));

        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(preview.Evaluation.Goals).Status);
        Assert.Equal(0, producer.Calls);
        Assert.Equal(limit, run.State.GetChargedCost().Observations);
        Assert.Equal(limit + 1, run.State.Reservations.Count);
        Assert.Empty(run.State.GoalMeasurements);
    }

    [Fact]
    public async Task GoalMeasurement_FailedOrCancelled_ChargedNothingWritten()
    {
        foreach (var cancel in new[] { false, true })
        {
            using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
            using var cancellation = new CancellationTokenSource();
            var producer = new AgentGoalEvidenceProducerFixture
            {
                OnMeasure = cancel
                    ? cancellation.Cancel
                    : () => throw new InvalidOperationException("Producer failed.")
            };
            if (cancel)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => PreviewAsync(run, producer, cancellationToken: cancellation.Token));
            }
            else
            {
                Assert.NotNull((await PreviewAsync(run, producer)).Value);
            }

            run.Reopen();
            var state = run.State;
            var reservation = Assert.Single(state.Reservations, entry => entry.Operation == AgentOperation.Observe);
            Assert.Equal(AgentReservationStatus.Failed, reservation.Status);
            Assert.Equal(1, state.GetChargedCost().Observations);
            Assert.Equal(1, producer.Calls);
            Assert.Empty(state.GoalMeasurements);
        }
    }

    [Fact]
    public async Task GoalMeasurement_LaterOmissionForSameContent_ReusesEarlierEvidence()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var first = Value(await PreviewAsync(run, new AgentGoalEvidenceProducerFixture()));
        var baselineId = first.Baseline.Revision.RevisionId;
        var baselineEvidence = run.State.GoalMeasurements[baselineId][0].Evidence;
        Assert.NotNull(baselineEvidence);

        var second = Value(await PreviewAsync(run,
            new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true }, addition: Id(5)));

        var reused = run.State.GoalMeasurements[baselineId][0];
        Assert.Equal(baselineEvidence.EvidenceId, reused.Evidence?.EvidenceId);
        Assert.True(reused.Reused);
        Assert.Equal(AgentGoalEvidenceProducerFixture.Omission, reused.OmissionReason);
        Assert.Equal(AgentGoalEvidenceProducerFixture.Omission,
            run.State.GoalMeasurements[second.Candidate.Revision.RevisionId][0].OmissionReason);
    }

    [Fact]
    public async Task GoalMeasurement_LaterOmissionForDifferentContent_ReportsUnknown()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var first = Value(await PreviewAsync(run, new AgentGoalEvidenceProducerFixture()));
        var baseline = first.Baseline.Revision;
        Assert.NotEqual(baseline.DeckHash, first.Candidate.Revision.DeckHash);

        // Why: A matching revision ID must never stand in for the checksum of the measured deck.
        var earlier = run.State.GoalMeasurements[baseline.RevisionId][0].Evidence!;
        RewriteStoredGoalEvidenceHash(run, baseline.RevisionId, earlier.DeckHash!, first.Candidate.Revision.DeckHash);
        Value(await PreviewAsync(run,
            new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true }, addition: Id(5)));

        var omitted = run.State.GoalMeasurements[baseline.RevisionId][0];
        Assert.Null(omitted.Evidence);
        Assert.False(omitted.Reused);
        Assert.Equal(AgentGoalEvidenceProducerFixture.Omission, omitted.OmissionReason);
        var refreshed = run.Evaluate(first, null, null);
        var goal = Assert.Single(refreshed.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, goal.Status);
        Assert.Contains("Baseline revision evidence could not be used.", goal.Reason, StringComparison.Ordinal);
        Assert.Contains(AgentGoalEvidenceProducerFixture.Omission, goal.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GoalMeasurement_ReusedEvidenceAfterReload_RetainsMarkerAndOmission()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var preview = Value(await PreviewAsync(run, new AgentGoalEvidenceProducerFixture()));
        var baselineId = preview.Baseline.Revision.RevisionId;
        var earlier = run.State.GoalMeasurements[baselineId][0].Evidence!;
        StoreOmission(run, preview);

        run.Reopen();

        var restored = run.State.GoalMeasurements[baselineId][0];
        Assert.Equal(earlier.EvidenceId, restored.Evidence?.EvidenceId);
        Assert.Equal(earlier.ObservedAt, restored.Evidence?.ObservedAt);
        Assert.True(restored.Reused);
        Assert.Equal(AgentGoalEvidenceProducerFixture.Omission, restored.OmissionReason);
    }

    [Fact]
    public async Task GoalMeasurement_OldStateWithoutReuseMarker_LoadsAndRequiresChecksumForReuse()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var preview = Value(await PreviewAsync(run, new AgentGoalEvidenceProducerFixture()));
        var baselineId = preview.Baseline.Revision.RevisionId;
        var earlier = run.State.GoalMeasurements[baselineId][0].Evidence!;
        RewriteStoredGoalEvidenceHash(run, baselineId, earlier.DeckHash!, deckHash: null);

        using var document = JsonDocument.Parse(File.ReadAllBytes(run.StatePath));
        var stored = document.RootElement.GetProperty("payload").GetProperty("goalMeasurements")
            .GetProperty(baselineId.ToString("D")).GetProperty("0");
        Assert.False(stored.TryGetProperty("reused", out _));
        Assert.False(stored.GetProperty("evidence").TryGetProperty("deckHash", out _));

        run.Reopen();
        var loaded = run.State.GoalMeasurements[baselineId][0];
        Assert.Equal(earlier.EvidenceId, loaded.Evidence?.EvidenceId);
        Assert.False(loaded.Reused);

        var omitted = StoreOmission(run, preview).GoalMeasurements[baselineId][0];
        Assert.Null(omitted.Evidence);
        Assert.False(omitted.Reused);
        Assert.Equal(AgentGoalEvidenceProducerFixture.Omission, omitted.OmissionReason);
    }

    [Fact]
    public async Task GoalReports_ReusedMeasurement_IncludeOriginalTimestampAndOmissionReason()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var producer = new AgentGoalEvidenceProducerFixture();
        var preview = Value(await PreviewAsync(run, producer));
        var reference = Value(await PreviewAsync(run, producer, addition: Id(5)));
        var earlier = run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId][0].Evidence!;
        var omitted = StoreOmission(run, preview);
        Assert.True(omitted.GoalMeasurements[preview.Candidate.Revision.RevisionId][0].Reused);

        run.Reopen();

        var refreshed = Value(await PreviewAsync(run, producer));
        AssertNotice(Assert.Single(refreshed.Evaluation.Goals).Reason);
        var compared = Value(run.Workflow.Compare(run.RunId, reference.Id, preview.Id));
        AssertNotice(Assert.Single(compared.Goals).Reason);

        var applied = run.Apply(preview);
        var decision = Assert.Single(applied.Decisions, decision => decision.Operation == AgentOperation.Apply);
        var applyReport = Value(run.Store.ReadBlob(run.RunId, Assert.Single(decision.EvidenceHashes)));
        AssertNotice(Assert.Single(applyReport.GetProperty("evaluation").GetProperty("goals").EnumerateArray())
            .GetProperty("reason").GetString());

        var finishReport = run.FinishReport(run.Finish());
        AssertNotice(Assert.Single(finishReport.GetProperty("factualEvidence").GetProperty("measurements").EnumerateArray())
            .GetProperty("reason").GetString());

        void AssertNotice(string? reason)
        {
            Assert.NotNull(reason);
            Assert.Equal(reason.TrimStart(), reason);
            Assert.Contains($"Evaluated revision reused an earlier measurement from {earlier.ObservedAt:O}", reason, StringComparison.Ordinal);
            Assert.Contains(AgentGoalEvidenceProducerFixture.Omission, reason, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AppendReuseNotice_MissingReason_ReturnsNoticeWithoutLeadingWhitespace(string? reason)
    {
        const string notice = "Evaluated revision reused an earlier measurement.";

        Assert.Equal(notice, AgentEvaluationGoals.AppendReuseNotice(reason, notice));
    }

    /// <summary>Returns the stored preview when its producer fails after the Observation is charged.</summary>
    [Fact]
    public async Task Preview_ProducerThrows_PreviewStoredGoalsUnknown()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var producer = new AgentGoalEvidenceProducerFixture
        {
            OnMeasure = () => throw new InvalidOperationException("Producer failed.")
        };

        var preview = Value(await PreviewAsync(run, producer));

        run.Reopen();
        Assert.Contains(preview.Id, run.State.RevisionPreviews.Keys);
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(preview.Evaluation.Goals).Status);
    }

    [Fact]
    public async Task GoalMeasurement_SealedGoalIndexParameter_NoCollision()
    {
        var request = GoalRequest(new AgentGoal { Kind = AgentGoalKind.DeckCount, Unit = AgentGoalUnit.Count }, RoleCount());
        using var run = new AgentWorkflowFixture(request with
        {
            ToolSettings = request.ToolSettings with { Parameters = new Dictionary<string, string> { ["goalIndex"] = "77" } }
        });
        var preview = Value(await PreviewAsync(run, new AgentGoalEvidenceProducerFixture()));

        var measurements = run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId];
        var measured = Assert.Single(measurements);
        Assert.Equal(1, measured.Key);
        var evidence = Assert.IsType<AgentEvidence<AgentGoalObservation>>(measured.Value.Evidence);
        Assert.Equal("77", Assert.Single(evidence.Settings.Parameters).Value);
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(EvaluationRequest(run, preview), preview.Candidate.Revision, evidence));
    }

    [Fact]
    public async Task Preview_CacheHitWithUnknown_Remeasures()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var producer = new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true };
        var first = Value(await PreviewAsync(run, producer));
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(first.Evaluation.Goals).Status);
        Assert.Equal(1, run.State.GetChargedCost().Observations);

        var second = Value(await PreviewAsync(run, producer));
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Candidate.Revision.RevisionId, second.Candidate.Revision.RevisionId);
        Assert.Equal(AgentGoalEvaluationStatus.Improved, Assert.Single(second.Evaluation.Goals).Status);
        Assert.All(run.State.GoalMeasurements.Values, goals => Assert.Null(goals[0].OmissionReason));

        Value(await PreviewAsync(run, producer));
        Assert.Equal(2, producer.Calls);
        Assert.Equal(2, run.State.GetChargedCost().Observations);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    [Fact]
    public async Task Preview_StaleReplay_MeasuredEvidenceAndChargesUnchanged()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var producer = new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true };
        var first = Value(await PreviewAsync(run, producer));
        var winner = Value(await PreviewAsync(run, producer, addition: Id(5)));
        Assert.Equal(winner.Candidate.Revision.RevisionId, run.Apply(winner).CurrentRevisionId);
        var beforeReplay = File.ReadAllBytes(run.StatePath);
        var charged = run.State.GetChargedCost();

        var replayed = Value(await PreviewAsync(run, producer));
        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(replayed.Evaluation.Goals).Status);
        Assert.Equal(2, producer.Calls);
        Assert.Equal(charged, run.State.GetChargedCost());
        Assert.Equal(beforeReplay, File.ReadAllBytes(run.StatePath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompleteGoalMeasurement_InvalidImportEvidence_RejectsPairUntilCorrected(bool wrongRevisionId)
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)) with { Goals = [RoleCount()] });
        var import = Value(run.Store.ImportAnalyzeVersion(run.RunId, Deck(100, Card(Id(4))), run.Catalog.Names));
        var target = new AgentGoalMeasurementTarget
        {
            BaselineRevisionId = run.Initial.RevisionId,
            CandidateRevisionId = import.RevisionId
        };

        var wrongTarget = run.Store.ReserveGoalMeasurement(run.RunId, target with { BaselineRevisionId = Id(5) }, AgentProvider.Local);
        Assert.Equal(AgentErrorCode.InvalidRunInput, wrongTarget.Error);
        Assert.Equal(0, run.State.GetChargedCost().Observations);
        var reservation = Value(run.Store.ReserveGoalMeasurement(run.RunId, target, AgentProvider.Local));

        var pair = AgentGoalEvidenceProducerFixture.Pair(run.Spec, run.Initial, import, [0]);
        // Why: Isolate revision ID validation from deck hash validation while exercising the same atomic write.
        var evidence = pair[import.RevisionId][0].Evidence!;
        var wrongPair = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>(pair)
        {
            [import.RevisionId] = new Dictionary<int, AgentGoalMeasurement>
            {
                [0] = new()
                {
                    Evidence = wrongRevisionId ? evidence with { DeckRevisionId = Id(5) }
                        : evidence with { DeckHash = run.Initial.DeckHash }
                }
            }
        };
        var rejected = run.Store.CompleteGoalMeasurement(run.RunId, reservation.ReservationId, wrongPair);
        Assert.Equal(AgentErrorCode.InvalidRunInput, rejected.Error);
        Assert.Empty(run.State.GoalMeasurements);
        Assert.Equal(AgentReservationStatus.Pending, run.State.Reservations[^1].Status);
        Value(run.Store.CompleteGoalMeasurement(run.RunId, reservation.ReservationId, pair));

        run.Reopen();
        var state = run.State;
        Assert.Equal(2, state.GoalMeasurements.Count);
        Assert.Equal(pair[run.Initial.RevisionId][0].Evidence!.EvidenceId, state.GoalMeasurements[run.Initial.RevisionId][0].Evidence!.EvidenceId);
        Assert.Equal(pair[import.RevisionId][0].Evidence!.EvidenceId, state.GoalMeasurements[import.RevisionId][0].Evidence!.EvidenceId);
        Assert.Equal(import.DeckHash, state.GoalMeasurements[import.RevisionId][0].Evidence!.DeckHash);
        Assert.Equal(AgentReservationStatus.Succeeded, state.Reservations.Single(entry => entry.ReservationId == reservation.ReservationId).Status);
        Assert.Equal(1, state.GetChargedCost().Observations);
    }

    [Fact]
    public async Task Preview_NoProducerKindGoals_NoObservation()
    {
        foreach (var kind in new[] { AgentGoalKind.StrategicAssessment, AgentGoalKind.RequiredPackage })
        {
            using var run = new AgentWorkflowFixture(GoalRequest(new AgentGoal { Kind = kind, Subject = "Unverified" }));
            var producer = new AgentGoalEvidenceProducerFixture();
            var preview = Value(await PreviewAsync(run, producer));

            Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(preview.Evaluation.Goals).Status);
            Value(await PreviewAsync(run, producer));
            Assert.Equal(0, producer.Calls);
            Assert.Equal(0, run.State.GetChargedCost().Observations);
        }
    }

    [Fact]
    public async Task Preview_OutOfPoolCandidate_NoMeasurement()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()) with
        {
            PoolMode = AgentPoolMode.OriginalOnly,
            ApproveAllLegal = false
        });
        var producer = new AgentGoalEvidenceProducerFixture();
        var preview = Value(await PreviewAsync(run, producer));

        Assert.Contains(preview.Candidate.Validation.Failures, failure => failure.Reason == AgentDeckValidationReason.Pool);
        Value(await PreviewAsync(run, producer));
        Assert.Equal(0, producer.Calls);
        Assert.Equal(0, run.State.GetChargedCost().Observations);
    }

    [Fact]
    public async Task Evaluate_OmissionReason_ReportedForGoal()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        var producer = new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true };
        var preview = Value(await PreviewAsync(run, producer));

        run.Reopen();
        var evaluated = run.Evaluate(preview, null, null);
        var goal = Assert.Single(evaluated.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, goal.Status);
        Assert.Contains(AgentGoalEvidenceProducerFixture.Omission, goal.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preview_StrategicAssessment_RecordedAsJudgment()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(Strategy()));
        var producer = new AgentGoalEvidenceProducerFixture();
        var judgment = StrategicAssessment();
        var preview = Value(await PreviewAsync(run, producer, strategicAssessments: [judgment]));
        run.Reopen();

        var baseline = preview.Baseline.Revision;
        var candidate = preview.Candidate.Revision;
        var state = run.State;
        var storedBaseline = state.GoalJudgments[baseline.RevisionId][0];
        var storedCandidate = state.GoalJudgments[candidate.RevisionId][0];
        Assert.Equal(judgment.Baseline, storedBaseline.Judgment);
        Assert.Equal(judgment.Candidate, storedCandidate.Judgment);
        Assert.Equal(Now, storedCandidate.RecordedAt);
        Assert.Empty(state.GoalMeasurements);
        Assert.Equal(0, producer.Calls);
        Assert.Equal(0, state.GetChargedCost().Observations);
        Assert.Equal(1, state.GetChargedCost().Proposals);

        var before = preview.Baseline.GoalEvidence[0];
        var after = preview.Candidate.GoalEvidence[0];
        Assert.Equal("goal-strategic", before.Tool);
        Assert.Equal("goal-strategic", after.Tool);
        Assert.Equal(storedCandidate.RecordedAt, after.ObservedAt);
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(EvaluationRequest(run, preview), baseline, before));
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(EvaluationRequest(run, preview), candidate, after));
        Assert.Null(AgentEvaluationEvidence.Compare(before, after));
        Assert.Equal(AgentQualitativeAssessment.Favorable, Assert.Single(preview.Evaluation.Goals).CandidateAssessment);
    }

    [Fact]
    public async Task Preview_StrategicAssessment_NotInPreviewId()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(Strategy()), proposals: 1);
        var producer = new AgentGoalEvidenceProducerFixture();
        var first = Value(await PreviewAsync(run, producer, strategicAssessments: [StrategicAssessment()]));
        var updated = StrategicAssessment(candidate: AgentQualitativeAssessment.Unfavorable);

        var replay = Value(await PreviewAsync(run, producer, strategicAssessments: [updated]));

        Assert.Equal(first.Id, replay.Id);
        Assert.Equal(first.Candidate.Revision.RevisionId, replay.Candidate.Revision.RevisionId);
        Assert.Equal(updated.Candidate, run.State.GoalJudgments[replay.Candidate.Revision.RevisionId][0].Judgment);
        Assert.Equal(updated.Candidate.Assessment, Assert.Single(replay.Evaluation.Goals).CandidateAssessment);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    [Fact]
    public async Task Preview_StrategicReplay_OmittedAddedChanged()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(Strategy(), Strategy() with { Priority = 2 }));
        var producer = new AgentGoalEvidenceProducerFixture();
        var first = Value(await PreviewAsync(run, producer, strategicAssessments: [StrategicAssessment()]));
        var candidateId = first.Candidate.Revision.RevisionId;
        var recorded = run.State.GoalJudgments[candidateId][0];
        var omitted = Value(await PreviewAsync(run, producer));
        Assert.Equal(recorded.EvidenceId, omitted.Candidate.GoalEvidence[0].EvidenceId);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, omitted.Evaluation.Goals[1].Status);

        var added = StrategicAssessment(index: 1);
        var withAdded = Value(await PreviewAsync(run, producer, strategicAssessments: [added]));
        Assert.Equal(added.Candidate.Assessment, withAdded.Evaluation.Goals[1].CandidateAssessment);
        Assert.Equal(recorded, run.State.GoalJudgments[candidateId][0]);

        var changed = StrategicAssessment(candidate: AgentQualitativeAssessment.Neutral);
        var withChanged = Value(await PreviewAsync(run, producer, strategicAssessments: [changed]));
        Assert.Equal(changed.Candidate.Assessment, withChanged.Evaluation.Goals[0].CandidateAssessment);
        Assert.Equal(added.Candidate, run.State.GoalJudgments[candidateId][1].Judgment);
        Assert.Equal(first.Id, withChanged.Id);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    [Fact]
    public async Task Preview_ReplayAfterApply_RecordsJudgmentOnly()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount(), Strategy()), proposals: 2);
        var producer = new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true };
        var first = Value(await PreviewAsync(run, producer, strategicAssessments: [StrategicAssessment(index: 1)]));
        var winner = Value(await PreviewAsync(run, producer, addition: Id(5),
            strategicAssessments: [StrategicAssessment(index: 1)]));
        Assert.Equal(winner.Candidate.Revision.RevisionId, run.Apply(winner).CurrentRevisionId);
        var charged = run.State.GetChargedCost();

        var changed = StrategicAssessment(index: 1, candidate: AgentQualitativeAssessment.Unfavorable);
        var replay = Value(await PreviewAsync(run, producer, strategicAssessments: [changed]));

        Assert.Equal(first.Id, replay.Id);
        Assert.Equal(changed.Candidate, run.State.GoalJudgments[first.Candidate.Revision.RevisionId][1].Judgment);
        Assert.Equal(changed.Candidate.Assessment, replay.Evaluation.Goals[1].CandidateAssessment);
        Assert.Equal(AgentGoalEvidenceProducerFixture.Omission, replay.Candidate.GoalEvidenceOmissions?[0]);
        Assert.Equal(charged, run.State.GetChargedCost());
        Assert.Equal(2, producer.Calls);
    }

    [Fact]
    public async Task Preview_SiblingJudgmentChange_SeenByApplyAndCompare()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(Strategy()));
        var producer = new AgentGoalEvidenceProducerFixture();
        var favorable = StrategicAssessment(baseline: AgentQualitativeAssessment.Favorable);
        var other = Value(await PreviewAsync(run, producer, strategicAssessments: [favorable]));
        var sibling = Value(await PreviewAsync(run, producer, addition: Id(5), strategicAssessments: [favorable]));
        Assert.Equal(AgentEvaluationDecision.ExplorationOnly, other.Evaluation.Decision);

        Value(await PreviewAsync(run, producer, addition: Id(5),
            strategicAssessments: [StrategicAssessment(candidate: AgentQualitativeAssessment.Unfavorable)]));

        var compared = Value(run.Workflow.Compare(run.RunId, sibling.Id, other.Id));
        var goal = Assert.Single(compared.Goals);
        Assert.Equal(AgentQualitativeAssessment.Unfavorable, goal.BaselineAssessment);
        Assert.Equal(AgentQualitativeAssessment.Favorable, goal.CandidateAssessment);
        Assert.Equal(other.Candidate.Revision.RevisionId, run.Apply(other).CurrentRevisionId);
    }

    [Fact]
    public async Task Preview_CallerStrategicEvidence_WinsOverJudgment()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(Strategy()));
        var producer = new AgentGoalEvidenceProducerFixture();
        var caller = AgentGoalEvidenceEnvelope.Create(run.Spec, run.Initial, AgentGoalKind.StrategicAssessment,
            new AgentGoalObservation { Assessment = AgentQualitativeAssessment.Unfavorable, Reason = "Caller found a weak engine." },
            "1", Now);
        var judgment = StrategicAssessment();
        var first = Value(await PreviewAsync(run, producer, CallerEvidence(caller), strategicAssessments: [judgment]));
        var replay = Value(await PreviewAsync(run, producer, strategicAssessments: [judgment]));

        Assert.Equal(caller.EvidenceId, first.Baseline.GoalEvidence[0].EvidenceId);
        Assert.Equal(caller.EvidenceId, replay.Baseline.GoalEvidence[0].EvidenceId);
        Assert.Equal(caller.Result!.Assessment, Assert.Single(replay.Evaluation.Goals).BaselineAssessment);
        Assert.Equal(judgment.Baseline, run.State.GoalJudgments[run.Initial.RevisionId][0].Judgment);
    }

    [Fact]
    public async Task Policy_MeasuredSatisfiedUnknownStrategic_NotSatisfiedAndApplyRejected()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount() with { Floor = 1 }, Strategy()));
        var preview = Value(await PreviewAsync(run, new AgentGoalEvidenceProducerFixture()));

        var current = AgentEvaluationPolicy.Evaluate(EvaluationRequest(run, preview) with { Candidate = null });

        // Why: A measured success does not resolve an unknown strategic goal.
        Assert.Equal(AgentEvaluationStoppingReason.NoImprovementAmongEvaluated, current.StoppingReason);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, current.Goals[1].Status);
        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, run.Workflow.Apply(run.RunId, preview.Id).Error);
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
    }

    private static AgentRunState StoreOmission(AgentWorkflowFixture run, AgentRevisionPreview preview) =>
        StoreMeasurementPair(run, preview,
            AgentGoalEvidenceProducerFixture.Pair(run.Spec, preview.Baseline.Revision, preview.Candidate.Revision, [0], omit: true));

    private static void RewriteStoredGoalEvidenceHash(
        AgentWorkflowFixture run, Guid revisionId, string originalHash, string? deckHash)
    {
        using var state = JsonDocument.Parse(File.ReadAllBytes(run.StatePath));
        var payload = state.RootElement.GetProperty("payload");
        var evidence = payload.GetProperty("goalMeasurements").GetProperty(revisionId.ToString("D")).GetProperty("0")
            .GetProperty("evidence").GetRawText();
        var property = $"\"deckHash\":\"{originalHash}\"";
        var replacement = deckHash is null
            ? evidence.Replace($"{property},", "", StringComparison.Ordinal)
            : evidence.Replace(property, $"\"deckHash\":\"{deckHash}\"", StringComparison.Ordinal);
        Assert.NotEqual(evidence, replacement);

        // Why: Simulate pre-validation state without passing invalid evidence through the live write path.
        var edited = payload.GetRawText().Replace(evidence, replacement, StringComparison.Ordinal);
        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(edited)));
        File.WriteAllText(run.StatePath, $"{{\"sha256\":\"{checksum}\",\"payload\":{edited}}}");
    }

    private static AgentRunState StoreMeasurementPair(AgentWorkflowFixture run, AgentRevisionPreview preview,
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> pair)
    {
        var target = new AgentGoalMeasurementTarget
        {
            PreviewId = preview.Id,
            BaselineRevisionId = preview.Baseline.Revision.RevisionId,
            CandidateRevisionId = preview.Candidate.Revision.RevisionId
        };
        var reservation = Value(run.Store.ReserveGoalMeasurement(run.RunId, target, run.Spec.Authorization.KnowledgeSource));
        return Value(run.Store.CompleteGoalMeasurement(run.RunId, reservation.ReservationId, pair));
    }

    private static AgentGoal Strategy() => new() { Kind = AgentGoalKind.StrategicAssessment, Priority = 1 };

    private static AgentPreviewStrategicAssessment StrategicAssessment(
        int index = 0, AgentQualitativeAssessment baseline = AgentQualitativeAssessment.Neutral,
        AgentQualitativeAssessment candidate = AgentQualitativeAssessment.Favorable) =>
        new()
        {
            GoalIndex = index,
            Baseline = new AgentStrategicJudgment { Assessment = baseline, Reason = "Baseline engine assessment." },
            Candidate = new AgentStrategicJudgment { Assessment = candidate, Reason = "Candidate engine assessment." }
        };

    private static AgentRunInitRequest GoalRequest(params AgentGoal[] goals) =>
        Request(AgentMode.Tune, Deck(100)) with { Goals = goals };

    private static AgentGoal RoleCount() =>
        new() { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = "draw" };

    private static Task<AgentRunStoreResult<AgentRevisionPreview>> PreviewAsync(
        AgentWorkflowFixture run, AgentGoalEvidenceProducerFixture producer, AgentRevisionEvidence? baselineEvidence = null,
        Guid? addition = null, CancellationToken cancellationToken = default,
        IReadOnlyList<AgentPreviewStrategicAssessment>? strategicAssessments = null) =>
        run.WorkflowWithGoalEvidence(producer).PreviewAsync(run.RunId, new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(addition ?? Id(4))],
            Removes = [Card(Island)]
        }, baselineEvidence, rationale: null, resolveCards: null, cancellationToken, strategicAssessments);

    private static AgentRevisionEvidence CallerEvidence(AgentEvidence<AgentGoalObservation> evidence) =>
        new() { Goals = new Dictionary<int, AgentEvidence<AgentGoalObservation>> { [0] = evidence } };

    private static AgentEvaluationRequest EvaluationRequest(AgentWorkflowFixture run, AgentRevisionPreview preview) =>
        new()
        {
            Spec = run.Spec,
            Baseline = preview.Baseline,
            Candidate = preview.Candidate,
            EvidenceWindowStart = run.Spec.Authorization.Budget.StartedAt,
            EvidenceWindowEnd = Now,
            EvaluatedAt = Now
        };
}
