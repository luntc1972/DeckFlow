using DeckFlow.Core.Agent;
using Xunit;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies which stored evaluation a proposal decision acts on.</summary>
public sealed class AgentProposalEvaluationStoreTests
{
    private const string ChangedHash = "The agent evaluated this proposal again after it was shown.";
    private const string Behind = "The stored evaluation of this proposal is out of date.";
    private const string RejectReason = "Keep the current deck.";

    /// <summary>Projects the judgment and evaluation from the second preview.</summary>
    [Fact]
    public async Task Preview_RepeatedWithOtherJudgments_ReplacesStoredEvaluation()
    {
        using var run = NewRun();
        var (first, second) = await ReevaluateAsync(run, favorableFirst: false);

        Assert.NotEqual(first.BlobHash, second.BlobHash);
        Assert.Equal(AgentEvaluationDecision.Accepted, second.Preview.Evaluation.Decision);
        Assert.Equal(CandidateReason(AgentQualitativeAssessment.Favorable),
            second.Preview.Candidate.GoalEvidence![0].Result!.Reason);
    }

    /// <summary>Keeps the artifact when caller evidence takes precedence in Tune.</summary>
    [Fact]
    public async Task Preview_RepeatedJudgmentShadowedByCallerEvidence_KeepsHash()
    {
        using var run = NewRun();
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Unfavorable);
        var baseline = CallerEvidence(run, preview.Baseline.Revision, AgentQualitativeAssessment.Unfavorable);
        var candidate = CallerEvidence(run, preview.Candidate.Revision, AgentQualitativeAssessment.Favorable);
        run.Evaluate(preview, baseline, candidate);
        var first = Read(run, preview.Id);
        Assert.Equal(candidate.Goals[0].EvidenceId, first.Preview.Candidate.GoalEvidence![0].EvidenceId);
        Assert.Equal(baseline.Goals[0].EvidenceId, first.Preview.Baseline.GoalEvidence![0].EvidenceId);
        var previousJudgment = run.State.GoalJudgments[first.CandidateRevisionId][0];

        var repeated = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);

        Assert.Equal(preview.Id, repeated.Id);
        var recorded = run.State.GoalJudgments[first.CandidateRevisionId][0];
        Assert.NotEqual(previousJudgment.EvidenceId, recorded.EvidenceId);
        Assert.Equal(AgentQualitativeAssessment.Favorable, recorded.Judgment.Assessment);
        Assert.Equal(first.BlobHash, Read(run, repeated.Id).BlobHash);
    }

    /// <summary>Judgments shared with a sibling do not refresh the sibling when its caller evidence still wins.</summary>
    [Fact]
    public async Task RefreshOpenProposals_UnchangedSiblingEvidence_SkipsDecisionRefreshAndKeepsHash()
    {
        using var run = NewRun();
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var sibling = await PreviewAsync(run, AgentQualitativeAssessment.Favorable, remove: Second);
        run.Evaluate(sibling,
            CallerEvidence(run, sibling.Baseline.Revision, AgentQualitativeAssessment.Unfavorable),
            CallerEvidence(run, sibling.Candidate.Revision, AgentQualitativeAssessment.Favorable));
        var before = run.State;
        Assert.Equal(AgentStoredProposalStatus.Pending, Read(run, sibling.Id).Status);
        var refreshed = new List<string>();

        var replay = run.Store.SaveRevisionPreview(run.RunId, preview, reservationId: null,
            strategicAssessments: [NewBaselineAssessment()], refreshEvaluation: RefreshStoredEvidence,
            decisionRefresh: (state, draft) =>
            {
                refreshed.Add(draft.Id);
                return RefreshStoredEvidence(state, draft);
            });

        Assert.Null(replay.Error);
        Assert.Equal(preview.Id, Assert.Single(refreshed));
        Assert.NotEqual(before.RevisionPreviews[preview.Id], run.State.RevisionPreviews[preview.Id]);
        Assert.Equal(before.RevisionPreviews[sibling.Id], run.State.RevisionPreviews[sibling.Id]);
    }

    /// <summary>Refuses either order of repeated evaluation when Apply names the first hash.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_HashFromBeforeNewJudgments_RefusesWithoutDecision(bool favorableFirst)
    {
        using var run = NewRun();
        var (first, second) = await ReevaluateAsync(run, favorableFirst);

        AssertRefused(run, second.Preview, apply: true, first.BlobHash, ChangedHash);
    }

    /// <summary>Refuses a Reject of the earlier evaluation without a write.</summary>
    [Fact]
    public async Task Reject_HashFromBeforeNewJudgments_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var (first, second) = await ReevaluateAsync(run, favorableFirst: false);

        AssertRefused(run, second.Preview, apply: false, first.BlobHash, ChangedHash);
    }

    /// <summary>Applies or records a refusal with the evaluation shown to the owner.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_HashAfterNewJudgments_ActsOnShownEvaluation(bool favorableFirst)
    {
        using var run = NewRun();
        var (_, shown) = await ReevaluateAsync(run, favorableFirst);

        AssertApplyMatches(run, shown, favorableFirst ? AgentErrorCode.RevisionExplorationOnly : null);
    }

    /// <summary>Refreshes another pending proposal when its shared baseline judgment changes.</summary>
    [Fact]
    public async Task Preview_NewBaselineJudgmentFromSibling_ReplacesOtherUndecidedProposal()
    {
        using var run = NewRun();
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var first = Read(run, preview.Id);
        var sibling = await PreviewAsync(run, AgentQualitativeAssessment.Favorable,
            remove: Second, baseline: AgentQualitativeAssessment.Neutral);
        Assert.NotEqual(preview.Id, sibling.Id);
        Assert.Equal(first.BaseRevisionId, sibling.Changes.BaseRevisionId);

        var shown = Read(run, preview.Id);
        Assert.NotEqual(first.BlobHash, shown.BlobHash);
        Assert.Equal(AgentQualitativeAssessment.Neutral, shown.Preview.Baseline.GoalEvidence![0].Result!.Assessment);
        AssertRefused(run, preview, apply: true, first.BlobHash, ChangedHash);
    }

    /// <summary>Keeps the artifact named by a recorded Reject when a sibling is evaluated.</summary>
    [Fact]
    public async Task Preview_NewJudgments_KeepsEvaluationOfDecidedProposal()
    {
        using var run = NewRun();
        var decided = await PreviewAsync(run, AgentQualitativeAssessment.Unfavorable);
        var sibling = await PreviewAsync(run, AgentQualitativeAssessment.Favorable, remove: Second);
        run.Reject(decided.Id, RejectReason);
        var first = Read(run, decided.Id);
        Assert.Equal(AgentStoredProposalStatus.Rejected, first.Status);
        Assert.Equal(AgentStoredProposalStatus.Pending, Read(run, sibling.Id).Status);
        Assert.Equal(first.BaseRevisionId, sibling.Changes.BaseRevisionId);

        var repeated = await PreviewAsync(run, AgentQualitativeAssessment.Favorable,
            remove: Second, baseline: AgentQualitativeAssessment.Neutral);

        Assert.Equal(sibling.Id, repeated.Id);
        Assert.Equal(AgentQualitativeAssessment.Neutral, run.State.GoalJudgments[first.BaseRevisionId][0].Judgment.Assessment);
        Assert.Equal(first.BlobHash, Read(run, decided.Id).BlobHash);
    }

    /// <summary>Replaying a successful reservation refreshes other proposals sharing the judged base.</summary>
    [Fact]
    public async Task SaveRevisionPreview_SucceededReservationReplayed_RefreshesUndecidedSibling()
    {
        using var run = NewRun();
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var reservation = Assert.Single(run.State.Reservations, entry => entry.Operation == AgentOperation.Preview);
        Assert.Equal(AgentReservationStatus.Succeeded, reservation.Status);
        var sibling = await PreviewAsync(run, AgentQualitativeAssessment.Favorable, remove: Second);
        var before = Read(run, sibling.Id);
        Assert.Equal(AgentStoredProposalStatus.Pending, before.Status);

        var replay = run.Store.SaveRevisionPreview(run.RunId, preview, reservation.ReservationId,
            strategicAssessments: [NewBaselineAssessment()], refreshEvaluation: RefreshStoredEvidence,
            decisionRefresh: RefreshStoredEvidence);

        Assert.Null(replay.Error);
        Assert.Equal(preview.Id, replay.Value!.Id);
        var refreshed = Read(run, sibling.Id);
        Assert.NotEqual(before.BlobHash, refreshed.BlobHash);
        Assert.Equal(AgentQualitativeAssessment.Neutral, refreshed.Preview.Baseline.GoalEvidence![0].Result!.Assessment);
    }

    /// <summary>A cached preview refreshes an undecided sibling and preserves a rejected sibling's artifact.</summary>
    [Fact]
    public async Task Preview_CachedWithNewBaselineJudgment_RefreshesOnlyUndecidedSibling()
    {
        using var run = NewRun();
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var pending = await PreviewAsync(run, AgentQualitativeAssessment.Favorable, remove: Second);
        var rejected = await run.PreviewAsync(adds: [Card(Land, 2)], removes: [Card(First), Card(Second)]);
        run.Reject(rejected.Id, RejectReason);
        var pendingBefore = Read(run, pending.Id);
        var rejectedBefore = Read(run, rejected.Id);
        Assert.Equal(AgentStoredProposalStatus.Pending, pendingBefore.Status);
        Assert.Equal(AgentStoredProposalStatus.Rejected, rejectedBefore.Status);
        Assert.Equal(preview.Changes.BaseRevisionId, pendingBefore.BaseRevisionId);
        Assert.Equal(preview.Changes.BaseRevisionId, rejectedBefore.BaseRevisionId);

        var replay = await PreviewAsync(run, AgentQualitativeAssessment.Favorable,
            remove: First, baseline: AgentQualitativeAssessment.Neutral);

        Assert.Equal(preview.Id, replay.Id);
        var refreshed = Read(run, pending.Id);
        Assert.NotEqual(pendingBefore.BlobHash, refreshed.BlobHash);
        Assert.Equal(AgentQualitativeAssessment.Neutral, refreshed.Preview.Baseline.GoalEvidence![0].Result!.Assessment);
        Assert.Equal(rejectedBefore.BlobHash, Read(run, rejected.Id).BlobHash);
    }

    /// <summary>Refreshes an Analyze proposal from a stored version and refuses its old hash.</summary>
    [Fact]
    public async Task Preview_AnalyzeRunEarlierVersion_ReplacesEvaluationAndRefusesOldHash()
    {
        using var run = NewRun(AgentMode.Analyze);
        var parent = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var baseId = parent.Candidate.Revision.RevisionId;
        Assert.NotEqual(run.Initial.RevisionId, baseId);
        Assert.Contains(baseId, run.State.AnalyzeVersions.Keys);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Unfavorable, remove: Second, baseId: baseId);
        var first = Read(run, preview.Id);
        Assert.Equal(AgentStoredProposalStatus.Superseded, first.Status);

        var repeated = await PreviewAsync(run, AgentQualitativeAssessment.Favorable, remove: Second, baseId: baseId);

        Assert.Equal(preview.Id, repeated.Id);
        Assert.NotEqual(first.BlobHash, Read(run, preview.Id).BlobHash);
        AssertRefused(run, preview, apply: false, first.BlobHash, ChangedHash);
    }

    /// <summary>Refreshes a superseded proposal before rollback makes it pending again.</summary>
    [Fact]
    public async Task Rollback_SiblingReplayedWhileSuperseded_IsDecidedOnItsShownHash()
    {
        using var run = NewRun();
        var applied = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var sibling = await PreviewAsync(run, AgentQualitativeAssessment.Unfavorable, remove: Second);
        run.Apply(applied);
        var first = Read(run, sibling.Id);
        Assert.Equal(AgentStoredProposalStatus.Superseded, first.Status);

        var repeated = await PreviewAsync(run, AgentQualitativeAssessment.Favorable,
            remove: Second, baseId: first.BaseRevisionId);

        Assert.Equal(sibling.Id, repeated.Id);
        var refreshed = Read(run, sibling.Id);
        Assert.NotEqual(first.BlobHash, refreshed.BlobHash);
        Assert.Equal(AgentStoredProposalStatus.Superseded, refreshed.Status);
        Assert.Equal(first.BaseRevisionId, run.Rollback().CurrentRevisionId);
        var shown = Read(run, sibling.Id);
        Assert.Equal(AgentStoredProposalStatus.Pending, shown.Status);
        Assert.Equal(refreshed.BlobHash, shown.BlobHash);
        AssertApplyMatches(run, shown, refusal: null);
    }

    /// <summary>Refreshes a sibling when the producer fills its baseline omission.</summary>
    [Fact]
    public async Task Measure_NewBaselineMeasurement_ReplacesSiblingProposal()
    {
        using var run = NewRun(withMeasuredGoal: true);
        var producer = new BaselineMeasurementProducer();
        var preview = await run.PreviewAsync(adds: [Card(Land)], removes: [Card(First)], producer: producer);
        var first = Read(run, preview.Id);
        Assert.Contains(1, first.Preview.Baseline.GoalEvidenceOmissions!.Keys);

        var sibling = await run.PreviewAsync(adds: [Card(Land)], removes: [Card(Second)], producer: producer);

        Assert.NotEqual(preview.Id, sibling.Id);
        Assert.Equal(first.BaseRevisionId, sibling.Changes.BaseRevisionId);
        var measured = run.State.GoalMeasurements[first.BaseRevisionId][1].Evidence!;
        Assert.Equal(1m, measured.Result!.Value);
        var shown = Read(run, preview.Id);
        Assert.NotEqual(first.BlobHash, shown.BlobHash);
        Assert.Equal(measured.EvidenceId, shown.Preview.Baseline.GoalEvidence![1].EvidenceId);
    }

    /// <summary>Records a direct measurement without replacing the stored evaluation.</summary>
    [Fact]
    public async Task CompleteGoalMeasurement_WithoutRefresh_StoresNoEvaluation()
    {
        using var run = NewRun(withMeasuredGoal: true);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var first = Read(run, preview.Id);
        var artifacts = CaptureBlobs(run);

        CompleteMeasurement(run, first);

        AssertBlobsEqual(artifacts, run);
    }

    /// <summary>Changed omissions alone stale the shown hash and replace the stored artifact on refresh.</summary>
    [Fact]
    public async Task Decide_OnlyGoalEvidenceOmissionsChanged_RefusesUntilRefresh()
    {
        using var run = NewRun(withMeasuredGoal: true);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var shown = Read(run, preview.Id);
        const string omissionReason = "The measurement source did not return an observation.";
        var target = new AgentGoalMeasurementTarget
        {
            PreviewId = shown.PreviewId,
            BaselineRevisionId = shown.BaseRevisionId,
            CandidateRevisionId = shown.CandidateRevisionId
        };
        var omissions = new Dictionary<int, AgentGoalMeasurement> { [1] = new() { OmissionReason = omissionReason } };
        var measurements = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>
        {
            [target.BaselineRevisionId] = omissions,
            [target.CandidateRevisionId] = omissions
        };

        CompleteWithOmissions(decisionRefresh: null);

        AssertRefused(run, preview, apply: false, shown.BlobHash, Behind);

        CompleteWithOmissions(RefreshStoredEvidence);

        var refreshed = Read(run, preview.Id);
        Assert.NotEqual(shown.BlobHash, refreshed.BlobHash);
        Assert.Equal(shown.Preview.Baseline.GoalEvidence![0].EvidenceId, refreshed.Preview.Baseline.GoalEvidence![0].EvidenceId);
        Assert.Equal(shown.Preview.Candidate.GoalEvidence![0].EvidenceId, refreshed.Preview.Candidate.GoalEvidence![0].EvidenceId);
        Assert.False(refreshed.Preview.Baseline.GoalEvidence.ContainsKey(1));
        Assert.False(refreshed.Preview.Candidate.GoalEvidence.ContainsKey(1));
        Assert.Equal(omissionReason, refreshed.Preview.Baseline.GoalEvidenceOmissions![1]);
        Assert.Equal(omissionReason, refreshed.Preview.Candidate.GoalEvidenceOmissions![1]);
        Assert.Null(run.TryReject(preview.Id, RejectReason, refreshed.BlobHash).Error);

        void CompleteWithOmissions(Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview>? decisionRefresh)
        {
            var reserved = run.Store.ReserveGoalMeasurement(run.RunId, target, run.State.RunSpec.Authorization.KnowledgeSource);
            Assert.Null(reserved.Error);
            Assert.Null(run.Store.CompleteGoalMeasurement(run.RunId, reserved.Value!.ReservationId, measurements, decisionRefresh).Error);
        }
    }

    /// <summary>Null legacy records do not supply evidence during refresh or matching-hash rejection.</summary>
    [Fact]
    public async Task RefreshOpenProposals_NullGoalRecords_RefreshesAndAllowsDecision()
    {
        using var run = NewRun(withMeasuredGoal: true);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var sibling = await run.PreviewAsync(adds: [Card(Land)], removes: [Card(Second)]);
        var before = Read(run, sibling.Id);
        run.WriteNullGoalRecord("goalJudgments", before.CandidateRevisionId, 0);
        run.WriteNullGoalRecord("goalMeasurements", before.CandidateRevisionId, 1);

        var replay = run.Store.SaveRevisionPreview(run.RunId, preview, reservationId: null,
            strategicAssessments: [NewBaselineAssessment()], refreshEvaluation: RefreshStoredEvidence,
            decisionRefresh: RefreshStoredEvidence);

        Assert.Null(replay.Error);
        var refreshed = Read(run, sibling.Id);
        Assert.NotEqual(before.BlobHash, refreshed.BlobHash);
        Assert.Equal(AgentQualitativeAssessment.Neutral, refreshed.Preview.Baseline.GoalEvidence![0].Result!.Assessment);
        Assert.Empty(refreshed.Preview.Candidate.GoalEvidence!);
        Assert.Null(run.State.GoalJudgments[before.CandidateRevisionId][0]);
        Assert.Null(run.State.GoalMeasurements[before.CandidateRevisionId][1]);
        Assert.Null(run.TryReject(sibling.Id, RejectReason, refreshed.BlobHash).Error);
        Assert.Equal(AgentStoredProposalStatus.Rejected, Read(run, sibling.Id).Status);
    }

    /// <summary>Refuses a matching hash when a direct measurement left the artifact behind.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Decide_StoredEvaluationBehind_RefusesWithoutDecision(bool apply)
    {
        using var run = NewRun(withMeasuredGoal: true);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var first = Read(run, preview.Id);
        CompleteMeasurement(run, first);

        AssertRefused(run, preview, apply, first.BlobHash, Behind);
    }

    /// <summary>Allows the same decision when the caller omits the expected hash.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Decide_StoredEvaluationBehindWithoutHash_RecordsDecision(bool apply)
    {
        using var run = NewRun(withMeasuredGoal: true);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        CompleteMeasurement(run, Read(run, preview.Id));

        Assert.Null(Decide(run, preview, apply, hash: null).Error);
        Assert.Equal(apply ? AgentOperation.Apply : AgentOperation.Reject, Assert.Single(run.State.Decisions).Operation);
    }

    /// <summary>Accepts unchanged evidence after the store and workflow reopen.</summary>
    [Theory]
    [InlineData(AgentMode.Tune, true)]
    [InlineData(AgentMode.Build, true)]
    [InlineData(AgentMode.Analyze, false)]
    public async Task Decide_MatchingHashOnUnchangedProposal_RecordsDecision(AgentMode mode, bool apply)
    {
        using var run = NewRun(mode);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable, remove: mode == AgentMode.Build ? null : First);
        var hash = Read(run, preview.Id).BlobHash;
        using var reopened = run.Reopen();
        var stored = Read(reopened, preview.Id);
        Assert.Equal(hash, stored.BlobHash);
        Assert.Equal(reopened.State.GoalJudgments[stored.CandidateRevisionId][0].EvidenceId,
            stored.Preview.Candidate.GoalEvidence![0].EvidenceId);

        Assert.Null(Decide(reopened, stored.Preview, apply, hash).Error);
        Assert.Equal(apply ? AgentOperation.Apply : AgentOperation.Reject, Assert.Single(reopened.State.Decisions).Operation);
    }

    /// <summary>Refuses a Build artifact whose caller evidence disagrees with the recorded judgment.</summary>
    [Fact]
    public async Task Apply_BuildRunCallerEvidenceAgainstRecordedJudgment_RefusesWithMatchingHash()
    {
        using var run = NewRun(AgentMode.Build);
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable, remove: null);
        Assert.Equal(100L, preview.Candidate.Validation.TotalCardCount);
        Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);
        var before = Read(run, preview.Id);
        var caller = CallerEvidence(run, preview.Candidate.Revision, AgentQualitativeAssessment.Unfavorable);
        run.Evaluate(preview, baselineEvidence: null, candidateEvidence: caller);
        var shown = Read(run, preview.Id);
        Assert.Equal(AgentQualitativeAssessment.Favorable,
            run.State.GoalJudgments[shown.CandidateRevisionId][0].Judgment.Assessment);
        Assert.Equal(caller.Goals[0].EvidenceId, shown.Preview.Candidate.GoalEvidence![0].EvidenceId);
        Assert.Equal(AgentEvaluationDecision.Rejected, shown.Preview.Evaluation.Decision);
        Assert.NotEqual(before.BlobHash, shown.BlobHash);
        Assert.Equal(shown.BlobHash, run.State.RevisionPreviews[preview.Id]);

        AssertRefused(run, preview, apply: true, shown.BlobHash, Behind);
        Assert.Null(run.TryApply(preview).Error);
        Assert.Equal(AgentOperation.Apply, Assert.Single(run.State.Decisions).Operation);
    }

    /// <summary>Records the deadline refusal even when the evaluation hash matches.</summary>
    [Fact]
    public async Task Decide_DeadlinePassedWithMatchingHash_RecordsRefusal()
    {
        using var run = NewRun();
        var preview = await PreviewAsync(run, AgentQualitativeAssessment.Favorable);
        var shown = Read(run, preview.Id);
        Assert.Equal(AgentEvaluationDecision.Accepted, shown.Preview.Evaluation.Decision);
        run.AdvancePastDeadline();

        Assert.Equal(AgentErrorCode.DeadlineExpired, run.TryApply(preview, shown.BlobHash).Error);
        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(AgentErrorCode.DeadlineExpired, decision.RefusalCode);
    }

    private static AgentRunReaderFixture NewRun(AgentMode mode = AgentMode.Tune, bool withMeasuredGoal = false) =>
        new(Deck(mode == AgentMode.Build ? 99 : 100, Card(First), Card(Second)), mode,
            goals: withMeasuredGoal ? null : [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }],
            withMeasuredGoal: withMeasuredGoal);

    private static Task<AgentRevisionPreview> PreviewAsync(AgentRunReaderFixture run, AgentQualitativeAssessment candidate,
        Guid? remove, AgentQualitativeAssessment baseline = AgentQualitativeAssessment.Unfavorable,
        Guid? baseId = null) =>
        run.PreviewAsync(adds: [Card(Land)], removes: remove is { } cardId ? [Card(cardId)] : [], baseRevisionId: baseId,
            assessments:
            [
                new AgentPreviewStrategicAssessment
                {
                    GoalIndex = 0,
                    Baseline = new AgentStrategicJudgment { Assessment = baseline, Reason = $"Baseline is {baseline}." },
                    Candidate = new AgentStrategicJudgment { Assessment = candidate, Reason = CandidateReason(candidate) }
                }
            ]);

    private static Task<AgentRevisionPreview> PreviewAsync(AgentRunReaderFixture run, AgentQualitativeAssessment candidate) =>
        PreviewAsync(run, candidate, remove: First);

    private static AgentPreviewStrategicAssessment NewBaselineAssessment() => new()
    {
        GoalIndex = 0,
        Baseline = new AgentStrategicJudgment { Assessment = AgentQualitativeAssessment.Neutral, Reason = "New baseline judgment." },
        Candidate = new AgentStrategicJudgment
        {
            Assessment = AgentQualitativeAssessment.Favorable,
            Reason = CandidateReason(AgentQualitativeAssessment.Favorable)
        }
    };

    private static AgentRevisionPreview RefreshStoredEvidence(AgentRunState state, AgentRevisionPreview preview) =>
        preview with
        {
            Baseline = AgentRevisionWorkflow.MergeGoalEvidence(state, preview.Baseline),
            Candidate = AgentRevisionWorkflow.MergeGoalEvidence(state, preview.Candidate)
        };

    private static string CandidateReason(AgentQualitativeAssessment assessment) => $"Candidate is {assessment}.";

    private static async Task<(AgentStoredProposal First, AgentStoredProposal Second)> ReevaluateAsync(
        AgentRunReaderFixture run, bool favorableFirst)
    {
        var before = favorableFirst ? AgentQualitativeAssessment.Favorable : AgentQualitativeAssessment.Unfavorable;
        var after = favorableFirst ? AgentQualitativeAssessment.Unfavorable : AgentQualitativeAssessment.Favorable;
        var preview = await PreviewAsync(run, before);
        var first = Read(run, preview.Id);
        Assert.Equal(favorableFirst ? AgentEvaluationDecision.Accepted : AgentEvaluationDecision.ExplorationOnly,
            first.Preview.Evaluation.Decision);
        var repeated = await PreviewAsync(run, after);
        Assert.Equal(preview.Id, repeated.Id);
        Assert.Equal(after, run.State.GoalJudgments[first.CandidateRevisionId][0].Judgment.Assessment);
        return (first, Read(run, repeated.Id));
    }

    private static AgentStoredProposal Read(AgentRunReaderFixture run, string previewId)
    {
        var result = run.Store.ReadProposals(run.State);
        Assert.Null(result.Error);
        return Assert.Single(result.Value!, proposal => proposal.PreviewId == previewId);
    }

    private static AgentRevisionEvidence CallerEvidence(AgentRunReaderFixture run, AgentDeckRevision revision,
        AgentQualitativeAssessment assessment) =>
        new()
        {
            Goals = new Dictionary<int, AgentEvidence<AgentGoalObservation>>
            {
                [0] = AgentGoalEvidenceEnvelope.Create(run.State.RunSpec, revision, AgentGoalKind.StrategicAssessment,
                    new AgentGoalObservation { Assessment = assessment, Reason = $"Caller says {assessment}." },
                    "fixture", revision.CreatedAt)
            }
        };

    private static void CompleteMeasurement(AgentRunReaderFixture run, AgentStoredProposal shown)
    {
        Assert.False(shown.Preview.Baseline.GoalEvidence?.ContainsKey(1) ?? false);
        var state = run.State;
        var target = new AgentGoalMeasurementTarget
        {
            PreviewId = shown.PreviewId,
            BaselineRevisionId = shown.BaseRevisionId,
            CandidateRevisionId = shown.CandidateRevisionId
        };
        var reserved = run.Store.ReserveGoalMeasurement(run.RunId, target, state.RunSpec.Authorization.KnowledgeSource);
        Assert.Null(reserved.Error);
        var measurements = Measurements(state, shown.Preview.Baseline.Revision, shown.Preview.Candidate.Revision, 1,
            omitBaseline: false);

        var completed = run.Store.CompleteGoalMeasurement(run.RunId, reserved.Value!.ReservationId, measurements);

        Assert.Null(completed.Error);
        var updated = run.State;
        Assert.Equal(measurements[shown.BaseRevisionId][1].Evidence!.EvidenceId,
            updated.GoalMeasurements[shown.BaseRevisionId][1].Evidence!.EvidenceId);
        Assert.Equal(shown.BlobHash, updated.RevisionPreviews[shown.PreviewId]);
    }

    private static IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> Measurements(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate, int goalIndex, bool omitBaseline) =>
        new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>
        {
            [baseline.RevisionId] = new Dictionary<int, AgentGoalMeasurement>
            {
                [goalIndex] = omitBaseline ? new AgentGoalMeasurement { OmissionReason = "Baseline measurement unavailable." }
                    : Measure(state, baseline, 1)
            },
            [candidate.RevisionId] = new Dictionary<int, AgentGoalMeasurement> { [goalIndex] = Measure(state, candidate, 2) }
        };

    private static AgentGoalMeasurement Measure(AgentRunState state, AgentDeckRevision revision, decimal value) =>
        new()
        {
            Evidence = AgentGoalEvidenceEnvelope.Create(state.RunSpec, revision, AgentGoalKind.RoleCount,
                new AgentGoalObservation { Value = value }, "fixture", revision.CreatedAt)
        };

    private static void AssertApplyMatches(AgentRunReaderFixture run, AgentStoredProposal shown, AgentErrorCode? refusal)
    {
        var result = run.TryApply(shown.Preview, shown.BlobHash);
        Assert.Equal(refusal, result.Error);
        var decision = Read(run, shown.PreviewId).Decision;
        Assert.NotNull(decision);
        Assert.Equal(refusal is null ? AgentOperation.Apply : AgentOperation.Reject, decision.Operation);
        Assert.Equal(refusal, decision.RefusalCode);
        Assert.Equal(shown.Preview.Evaluation.Reason, decision.Rationale);
    }

    private static AgentRunStoreResult<AgentRunState> Decide(AgentRunReaderFixture run, AgentRevisionPreview preview,
        bool apply, string? hash) =>
        apply ? run.TryApply(preview, hash) : run.TryReject(preview.Id, RejectReason, hash);

    private static void AssertRefused(AgentRunReaderFixture run, AgentRevisionPreview preview,
        bool apply, string hash, string diagnostic)
    {
        var statePath = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
        var before = File.ReadAllBytes(statePath);
        var blobs = CaptureBlobs(run);

        var result = Decide(run, preview, apply, hash);

        Assert.Equal(AgentErrorCode.StaleRevision, result.Error);
        Assert.Equal(diagnostic, result.Diagnostic);
        Assert.Equal(before, File.ReadAllBytes(statePath));
        AssertBlobsEqual(blobs, run);
        Assert.Null(Read(run, preview.Id).Decision);
    }

    private static Dictionary<string, byte[]> CaptureBlobs(AgentRunReaderFixture run) =>
        Directory.GetFiles(Path.Combine(run.RunDirectory, "blobs")).ToDictionary(path => path, File.ReadAllBytes);

    private static void AssertBlobsEqual(Dictionary<string, byte[]> before, AgentRunReaderFixture run)
    {
        var after = CaptureBlobs(run);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (path, bytes) in before)
        {
            Assert.Equal(bytes, after[path]);
        }
    }

    private sealed class BaselineMeasurementProducer : IAgentGoalEvidenceProducer
    {
        private int _calls;

        /// <inheritdoc />
        public IReadOnlyList<AgentGoalKind> GoalKinds { get; } = [AgentGoalKind.RoleCount];

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
            AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
            IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken) =>
            Task.FromResult(Measurements(state, baseline, candidate, Assert.Single(goalIndexes), omitBaseline: _calls++ == 0));
    }
}
