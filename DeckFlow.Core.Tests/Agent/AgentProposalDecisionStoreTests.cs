using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Agent;
using Xunit;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies one locked decision per proposal and refusal without writes.</summary>
public sealed class AgentProposalDecisionStoreTests
{
    private const string StaleDiagnostic = "The preview's base is no longer the current revision.";
    private const string OutdatedHashDiagnostic = "The agent evaluated this proposal again after it was shown.";
    private const string DecisionReason = "Second reason.";

    /// <summary>Refuses an Apply for an outdated evaluation without writing run state or blobs.</summary>
    [Fact]
    public void Apply_OutdatedExpectedHash_RefusesWithoutDecision()
    {
        using var run = NewEvaluationRun();
        var (preview, outdatedHash) = Reevaluate(run);
        AssertRefused(run, preview, true, AgentErrorCode.StaleRevision,
            expectedPreviewHash: outdatedHash, diagnostic: OutdatedHashDiagnostic);
    }

    /// <summary>Refuses a Reject for an outdated evaluation without writing run state or blobs.</summary>
    [Fact]
    public void Reject_OutdatedExpectedHash_RefusesWithoutDecision()
    {
        using var run = NewEvaluationRun();
        var (preview, outdatedHash) = Reevaluate(run);
        AssertRefused(run, preview, false, AgentErrorCode.StaleRevision,
            expectedPreviewHash: outdatedHash, diagnostic: OutdatedHashDiagnostic);
    }

    /// <summary>Compares the expected hash using ordinal, case-sensitive equality.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_ExpectedHashDiffersOnlyInLetterCase_ReturnsStaleRevision(bool apply)
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First), Card(Second)]);
        var hash = run.State.RevisionPreviews[preview.Id];
        var differentCase = hash.ToUpperInvariant();
        Assert.NotEqual(hash, differentCase);
        Assert.Equal(hash, differentCase, ignoreCase: true);

        AssertRefused(run, preview, apply, AgentErrorCode.StaleRevision, expectedPreviewHash: differentCase,
            diagnostic: OutdatedHashDiagnostic);
    }

    /// <summary>Records an owner decision for the currently stored evaluation.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_MatchingExpectedHash_RecordsDecision(bool apply)
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First), Card(Second)]);
        AssertRecordedDecision(run, preview, apply, run.State.RevisionPreviews[preview.Id]);
    }

    /// <summary>Records a decision against the latest evaluation when the caller supplies no hash.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_NoExpectedHashAfterNewEvaluation_RecordsDecision(bool apply)
    {
        using var run = NewEvaluationRun();
        var (preview, _) = Reevaluate(run);
        AssertRecordedDecision(run, preview, apply, expectedPreviewHash: null);
    }

    /// <summary>Reports an existing decision before comparing the evaluation hash.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_DecidedProposalWithOutdatedHash_ReportsAlreadyDecided(bool apply)
    {
        using var run = NewEvaluationRun();
        var (preview, outdatedHash) = Reevaluate(run);
        run.Reject(preview.Id, "First reason.");
        AssertRefused(run, preview, apply, AgentErrorCode.ProposalAlreadyDecided, expectedPreviewHash: outdatedHash);
    }

    /// <summary>Reports a stale base before comparing the evaluation hash.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_StaleBaseWithOutdatedHash_KeepsBaseDiagnostic(bool apply)
    {
        using var run = NewEvaluationRun();
        var (preview, outdatedHash) = Reevaluate(run);
        var sibling = run.Evaluate(run.Preview(removes: [Card(Second), Card(Land)]), 40, 70);
        run.Apply(sibling);
        AssertRefused(run, preview, apply, AgentErrorCode.StaleRevision, expectedPreviewHash: outdatedHash);
    }

    /// <summary>Records a Reject when a matching evaluation still fails an Apply gate.</summary>
    [Fact]
    public void Apply_MatchingHashAndGateRefuses_RecordsReject()
    {
        using var run = new AgentRunReaderFixture(Deck(102, Card(First)),
            constraints: new AgentConstraints { ProhibitedCards = [First] });
        var preview = run.Preview(removes: [Card(Land)]);
        var hash = run.State.RevisionPreviews[preview.Id];

        Assert.Equal(AgentErrorCode.RevisionRejected, run.TryApply(preview, hash).Error);
        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(preview.Candidate.Revision.RevisionId, decision.RevisionId);
        Assert.Equal(AgentErrorCode.RevisionRejected, decision.RefusalCode);
    }

    /// <summary>Checks the evaluation hash in Analyze mode.</summary>
    [Fact]
    public void Reject_AnalyzeRunWithOutdatedHash_RefusesWithoutDecision()
    {
        using var run = NewEvaluationRun(AgentMode.Analyze);
        var (preview, outdatedHash) = Reevaluate(run);
        AssertRefused(run, preview, false, AgentErrorCode.StaleRevision,
            expectedPreviewHash: outdatedHash, diagnostic: OutdatedHashDiagnostic);
    }

    /// <summary>Verifies Apply AlreadyApplied RefusesWithoutDecision.</summary>
    [Fact]
    public void Apply_AlreadyApplied_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Apply(preview);
        AssertRefused(run, preview, true, AgentErrorCode.ProposalAlreadyDecided, direct: false);
    }

    /// <summary>Verifies Apply AlreadyRejected RefusesWithoutDecision.</summary>
    [Fact]
    public void Apply_AlreadyRejected_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Reject(preview.Id, "First reason.");
        AssertRefused(run, preview, true, AgentErrorCode.ProposalAlreadyDecided, direct: false);
    }

    /// <summary>Verifies Reject AlreadyRejected RefusesAndKeepsFirstReason.</summary>
    [Fact]
    public void Reject_AlreadyRejected_RefusesAndKeepsFirstReason()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Reject(preview.Id, "First reason.");
        AssertRefused(run, preview, false, AgentErrorCode.ProposalAlreadyDecided, direct: false);
        Assert.Equal("First reason.", Assert.Single(run.State.Decisions).Rationale);
    }

    /// <summary>Verifies Reject AlreadyApplied RefusesWithoutDecision.</summary>
    [Fact]
    public void Reject_AlreadyApplied_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Apply(preview);
        AssertRefused(run, preview, false, AgentErrorCode.ProposalAlreadyDecided, direct: false);
    }

    /// <summary>Verifies StoreReject DecidedCandidate RefusesWithoutDecision.</summary>
    [Fact]
    public void StoreReject_DecidedCandidate_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Apply(preview);
        AssertRefused(run, preview, false, AgentErrorCode.ProposalAlreadyDecided, direct: true);
    }

    /// <summary>Verifies StoreApply RejectedCandidate RefusesWithoutDecision.</summary>
    [Fact]
    public void StoreApply_RejectedCandidate_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Reject(preview.Id, "First reason.");
        AssertRefused(run, preview, true, AgentErrorCode.ProposalAlreadyDecided, direct: true);
    }

    /// <summary>Verifies Apply StaleBase KeepsDiagnosticText.</summary>
    [Fact]
    public void Apply_StaleBase_KeepsDiagnosticText()
    {
        using var run = NewRun();
        var stale = run.Preview(removes: [Card(Second)]);
        run.Apply(run.Preview(removes: [Card(First)]));
        AssertRefused(run, stale, true, AgentErrorCode.StaleRevision, direct: false);
    }

    /// <summary>Verifies Reject StaleBase RefusesWithoutDecision.</summary>
    [Fact]
    public void Reject_StaleBase_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var stale = run.Preview(removes: [Card(Second)]);
        run.Apply(run.Preview(removes: [Card(First)]));
        AssertRefused(run, stale, false, AgentErrorCode.StaleRevision, direct: false);
    }

    /// <summary>Verifies StoreApply StaleCandidate RefusesWithoutDecision.</summary>
    [Fact]
    public void StoreApply_StaleCandidate_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var stale = run.Preview(removes: [Card(Second)]);
        run.Apply(run.Preview(removes: [Card(First)]));
        AssertRefused(run, stale, true, AgentErrorCode.StaleRevision, direct: true);
    }

    /// <summary>Verifies StoreReject StaleCandidate RefusesWithoutDecision.</summary>
    [Fact]
    public void StoreReject_StaleCandidate_RefusesWithoutDecision()
    {
        using var run = NewRun();
        var stale = run.Preview(removes: [Card(Second)]);
        run.Apply(run.Preview(removes: [Card(First)]));
        AssertRefused(run, stale, false, AgentErrorCode.StaleRevision, direct: true);
    }

    /// <summary>Verifies Apply DecidedAndStale ReportsAlreadyDecided.</summary>
    [Fact]
    public void Apply_DecidedAndStale_ReportsAlreadyDecided()
    {
        using var run = NewRun();
        var rejected = run.Preview(removes: [Card(Second)]);
        run.Reject(rejected.Id, "Keep it.");
        run.Apply(run.Preview(removes: [Card(First)]));
        AssertRefused(run, rejected, true, AgentErrorCode.ProposalAlreadyDecided);
    }

    /// <summary>Verifies Reject SiblingBeforeAccept LeavesOtherProposalPending.</summary>
    [Fact]
    public void Reject_SiblingBeforeAccept_LeavesOtherProposalPending()
    {
        using var run = NewRun();
        var first = run.Preview(removes: [Card(First)]);
        var second = run.Preview(removes: [Card(Second)]);
        run.Reject(first.Id, "Prefer the sibling.");
        var proposals = AgentStoredProposalProjector.Project(run.State,
            hash => AgentRunStore.LoadRevisionArtifact<AgentRevisionPreview>(run.RunDirectory, hash));
        Assert.Equal(AgentStoredProposalStatus.Pending, Assert.Single(proposals, proposal => proposal.PreviewId == second.Id).Status);
        run.Apply(second);
        Assert.Equal(2, run.State.Decisions.Count);
        Assert.Equal(second.Candidate.Revision.RevisionId, run.State.CurrentRevisionId);
    }

    /// <summary>Verifies Refusal LeavesStateFileUnchanged.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Refusal_LeavesStateFileUnchanged(bool apply)
    {
        using var run = NewRun();
        var first = run.Preview(removes: [Card(First)]);
        var second = run.Preview(removes: [Card(Second)]);
        run.Apply(first);
        AssertRefused(run, first, apply, AgentErrorCode.ProposalAlreadyDecided);
        AssertRefused(run, second, apply, AgentErrorCode.StaleRevision);
    }

    /// <summary>Verifies Decide TwoThreadsSameProposal RecordsOneDecision.</summary>
    [Fact]
    public async Task Decide_TwoThreadsSameProposal_RecordsOneDecision()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        using var ready = new Barrier(2);
        Task<AgentRunStoreResult<AgentRunState>> Decide() => Task.Factory.StartNew(() =>
        {
            ready.SignalAndWait();
            return run.TryReject(preview.Id, "Concurrent owner decision.");
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var results = await Task.WhenAll(Decide(), Decide());
        Assert.Single(results, result => result.Error is null);
        Assert.Single(results, result => result.Error == AgentErrorCode.ProposalAlreadyDecided);
        Assert.Single(run.State.Decisions);
    }

    /// <summary>Concurrent Apply and Reject commit only one decision for a candidate.</summary>
    [Fact]
    public Task Decide_ApplyRacesRejectOnSameProposal_RecordsOneDecisionAndRefusesLoser() =>
        AssertDecisionRaceAsync(rejectSameProposal: true, AgentErrorCode.ProposalAlreadyDecided);

    /// <summary>Concurrent applies on the same base leave the losing candidate stale.</summary>
    [Fact]
    public Task Decide_ApplyRacesApplyOnSameBase_RecordsOneDecisionAndRefusesLoser() =>
        AssertDecisionRaceAsync(rejectSameProposal: false, AgentErrorCode.StaleRevision);

    /// <summary>Verifies StoreReject RevisionWithoutProposal StillRecords.</summary>
    [Fact]
    public void StoreReject_RevisionWithoutProposal_StillRecords()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Reject(preview.Id, "Unrelated decision.");
        var result = run.Store.Reject(run.RunId, run.Initial.RevisionId);
        Assert.Null(result.Error);
        Assert.Equal(2, run.State.Decisions.Count);
        Assert.Equal(run.Initial.RevisionId, run.State.Decisions[^1].RevisionId);
    }

    /// <summary>Verifies StoreReject IncompletePreviewArtifact FailsWithStateCorrupt.</summary>
    [Fact]
    public void StoreReject_IncompletePreviewArtifact_FailsWithStateCorrupt()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        var node = JsonSerializer.SerializeToNode(preview, AgentRunStore.JsonOptions)!;
        node["candidate"] = null;
        var bytes = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(node));
        var hash = AgentHash.Sha256(bytes);
        File.WriteAllBytes(AgentRunStore.BlobPath(run.RunDirectory, hash), bytes);
        var statePath = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
        var envelope = JsonNode.Parse(File.ReadAllBytes(statePath))!;
        var payload = envelope["payload"]!;
        payload["revisionPreviews"]![preview.Id] = hash;
        payload["blobHashes"]!.AsArray().Add(hash);
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
        File.WriteAllText(statePath, envelope.ToJsonString());
        var before = Capture(run);
        var result = run.Store.Reject(run.RunId, run.Initial.RevisionId);
        Assert.Equal(AgentErrorCode.StateCorrupt, result.Error);
        AssertUnchanged(before, run);
    }

    /// <summary>Records the gate refusal on the decision in the reopened run.</summary>
    [Fact]
    public void Apply_FailedGate_RecordsRefusalCode()
    {
        using var run = new AgentRunReaderFixture(Deck(102, Card(First)),
            constraints: new AgentConstraints { ProhibitedCards = [First] });
        var preview = run.Preview(removes: [Card(Land)]);
        Assert.Contains(preview.Evaluation.Gates, gate =>
            gate.Status == AgentEvaluationGateStatus.Failed && gate.ValidationReason == AgentDeckValidationReason.Conform);

        Assert.Equal(AgentErrorCode.RevisionRejected, run.TryApply(preview).Error);
        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(preview.Candidate.Revision.RevisionId, decision.RevisionId);
        Assert.Equal(AgentErrorCode.RevisionRejected, decision.RefusalCode);
    }

    /// <summary>Records the deadline refusal after the fixture clock reaches the sealed deadline.</summary>
    [Fact]
    public void Apply_DeadlineExpired_RecordsRefusalCode()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        var deadline = run.State.RunSpec.Authorization.Budget.Deadline;
        for (var time = run.Initial.CreatedAt; time < deadline; time = time.AddSeconds(1))
        {
            run.AdvanceClock();
        }

        Assert.Equal(AgentErrorCode.DeadlineExpired, run.TryApply(preview).Error);
        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(preview.Candidate.Revision.RevisionId, decision.RevisionId);
        Assert.Equal(AgentErrorCode.DeadlineExpired, decision.RefusalCode);
    }

    /// <summary>Records a single budget refusal for a proposal that passes evaluation.</summary>
    [Fact]
    public void Apply_BudgetExhausted_RecordsRefusalCodeOnce()
    {
        using var run = new AgentRunReaderFixture(Deck(107, Card(First)));
        var limit = run.State.RunSpec.Authorization.Budget.Limits.AcceptedRevisions;
        for (var accepted = 0; accepted < limit - 1; accepted++)
        {
            run.Apply(run.Preview(removes: [Card(Land)]));
        }
        var preview = run.Preview(removes: [Card(First)]);
        // Spend the last acceptance, then restore the pending proposal's base.
        run.Apply(run.Preview(removes: [Card(Land)]));
        run.Rollback();
        var before = run.State;
        Assert.Equal(limit, before.GetChargedCost().AcceptedRevisions);
        Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);

        Assert.Equal(AgentErrorCode.BudgetExhausted, run.TryApply(preview).Error);
        var refused = run.State;
        Assert.Equal(before.Decisions.Count + 1, refused.Decisions.Count);
        var decision = refused.Decisions[^1];
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(preview.Candidate.Revision.RevisionId, decision.RevisionId);
        Assert.Equal(AgentErrorCode.BudgetExhausted, decision.RefusalCode);
        Assert.Equal(AgentErrorCode.ProposalAlreadyDecided, run.TryApply(preview).Error);
        Assert.Equal(refused.Decisions.Count, run.State.Decisions.Count);
    }

    /// <summary>Leaves the refusal code unset for a Reject requested by the owner.</summary>
    [Fact]
    public void Reject_ByOwner_HasNoRefusalCode()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Reject(preview.Id, "Keep the card.");

        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Null(decision.RefusalCode);
    }

    /// <summary>Distinguishes a refused rollback from the earlier Apply of its target.</summary>
    [Fact]
    public void Rollback_Refused_RecordsRefusalCodeAndKeepsProposalApplied()
    {
        using var run = NewRun();
        var target = run.Preview(removes: [Card(First)]);
        run.Apply(target);
        var current = run.Preview(removes: [Card(Second)]);
        var before = run.Apply(current);
        var rejected = target.Evaluation with { Decision = AgentEvaluationDecision.Rejected };

        var result = run.Store.RestoreAncestor(run.RunId, before.CurrentRevisionId, target.Candidate.Revision.RevisionId,
            userAuthorized: false, assess: (_, _, _, _) => rejected, selectTargetEvidence: false);

        Assert.Equal(AgentErrorCode.RevisionRejected, result.Error);
        var state = run.State;
        Assert.Equal(before.CurrentRevisionId, state.CurrentRevisionId);
        Assert.Equal(before.Decisions.Count + 1, state.Decisions.Count);
        var decision = state.Decisions[^1];
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(target.Candidate.Revision.RevisionId, decision.RevisionId);
        Assert.Equal(AgentErrorCode.RevisionRejected, decision.RefusalCode);
        var proposals = AgentStoredProposalProjector.Project(state,
            hash => AgentRunStore.LoadRevisionArtifact<AgentRevisionPreview>(run.RunDirectory, hash));
        Assert.Equal(AgentStoredProposalStatus.Applied, Assert.Single(proposals, proposal => proposal.PreviewId == target.Id).Status);
    }

    /// <summary>Opens a checksummed run whose decision predates the refusal code field.</summary>
    [Fact]
    public void Decision_OlderFileWithoutRefusalCode_Loads()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        run.Reject(preview.Id, "Keep the card.");
        var statePath = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
        var envelope = JsonNode.Parse(File.ReadAllBytes(statePath))!;
        var payload = envelope["payload"]!;
        Assert.True(payload["decisions"]![0]!.AsObject().Remove("refusalCode"));
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
        File.WriteAllText(statePath, envelope.ToJsonString());

        var opened = run.Store.Open(run.RunId);
        Assert.Null(opened.Error);
        Assert.Null(Assert.Single(opened.Value!.Decisions).RefusalCode);
    }

    /// <summary>Compares refusal codes as part of decision equality.</summary>
    [Fact]
    public void Decision_DifferentRefusalCode_IsNotEqual()
    {
        var decision = new AgentRunDecision
        {
            Operation = AgentOperation.Reject,
            RevisionId = Guid.NewGuid(),
            CurrentRevisionId = Guid.NewGuid(),
            RecordedAt = DateTimeOffset.UnixEpoch,
            RefusalCode = AgentErrorCode.RevisionRejected,
        };

        Assert.NotEqual(decision, decision with { RefusalCode = AgentErrorCode.BudgetExhausted });
    }

    private static async Task AssertDecisionRaceAsync(bool rejectSameProposal, AgentErrorCode refusal)
    {
        for (var iteration = 0; iteration < 10; iteration++)
        {
            using var run = NewRun();
            var first = run.Preview(removes: [Card(First)]);
            var second = rejectSameProposal ? first : run.Preview(removes: [Card(Second)]);
            using var ready = new Barrier(2);
            Task<AgentRunStoreResult<AgentRunState>> Start(Func<AgentRunStoreResult<AgentRunState>> decide) =>
                Task.Factory.StartNew(() =>
                {
                    ready.SignalAndWait();
                    return decide();
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            var results = await Task.WhenAll(Start(() => run.TryApply(first)),
                Start(() => rejectSameProposal ? run.TryReject(second.Id, "Concurrent owner decision.") : run.TryApply(second)));

            var winner = Assert.IsType<AgentRunState>(Assert.Single(results, result => result.Error is null).Value);
            var loser = Assert.Single(results, result => result.Error == refusal);
            if (refusal == AgentErrorCode.StaleRevision)
            {
                Assert.Equal(StaleDiagnostic, loser.Diagnostic);
            }

            Assert.Single(winner.Decisions);

            var payload = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(winner, AgentRunStore.JsonOptions));
            var stateFile = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
            var hash = AgentHash.Sha256(payload);
            var json = System.Text.Encoding.UTF8.GetString(payload);
            var expected = $$"""{"sha256":"{{hash}}","payload":{{json}}}""";
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(expected), File.ReadAllBytes(stateFile));
        }
    }

    private static AgentRunReaderFixture NewRun() => new(Deck(102, Card(First), Card(Second)));

    private static AgentRunReaderFixture NewEvaluationRun(AgentMode mode = AgentMode.Trim) =>
        new(Deck(102, Card(First), Card(Second)), mode, goals:
        [
            new AgentGoal
            {
                Kind = AgentGoalKind.Castability,
                Unit = AgentGoalUnit.PercentagePoints,
                Direction = AgentGoalDirection.Increase
            }
        ]);

    private static (AgentRevisionPreview Preview, string OutdatedHash) Reevaluate(AgentRunReaderFixture run)
    {
        var first = run.Evaluate(run.Preview(removes: [Card(First), Card(Second)]), 40, 60);
        var outdatedHash = run.State.RevisionPreviews[first.Id];
        var second = run.Evaluate(first, 40, 70);

        Assert.Equal(first.Id, second.Id);
        Assert.NotEqual(outdatedHash, run.State.RevisionPreviews[second.Id]);
        return (second, outdatedHash);
    }

    private static void AssertRecordedDecision(AgentRunReaderFixture run, AgentRevisionPreview preview,
        bool apply, string? expectedPreviewHash)
    {
        var result = apply ? run.TryApply(preview, expectedPreviewHash) :
            run.TryReject(preview.Id, DecisionReason, expectedPreviewHash);
        Assert.Null(result.Error);
        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(apply ? AgentOperation.Apply : AgentOperation.Reject, decision.Operation);
        Assert.Equal(preview.Candidate.Revision.RevisionId, decision.RevisionId);
        if (!apply)
        {
            Assert.Equal(DecisionReason, decision.Rationale);
        }
    }

    private static void AssertRefused(AgentRunReaderFixture run, AgentRevisionPreview preview,
        bool apply, AgentErrorCode code, bool direct = false, string? expectedPreviewHash = null,
        string diagnostic = StaleDiagnostic)
    {
        var before = Capture(run);
        var budget = run.State.GetChargedCost();
        var count = run.State.Decisions.Count;
        var result = direct
            ? apply
                ? run.Store.Apply(run.RunId, run.State.CurrentRevisionId, preview.Candidate.Revision)
                : run.Store.Reject(run.RunId, preview.Candidate.Revision.RevisionId)
            : apply ? run.TryApply(preview, expectedPreviewHash) : run.TryReject(preview.Id, DecisionReason, expectedPreviewHash);
        Assert.Equal(code, result.Error);
        if (code == AgentErrorCode.StaleRevision)
        {
            Assert.Equal(diagnostic, result.Diagnostic);
        }
        AssertUnchanged(before, run);
        Assert.Equal(budget, run.State.GetChargedCost());
        Assert.Equal(count, run.State.Decisions.Count);
    }

    private static Dictionary<string, byte[]> Capture(AgentRunReaderFixture run) =>
        Directory.GetFiles(Path.Combine(run.RunDirectory, "blobs"))
            .Append(Path.Combine(run.RunDirectory, AgentRunStore.StateFileName))
            .ToDictionary(path => path, File.ReadAllBytes);

    private static void AssertUnchanged(Dictionary<string, byte[]> before, AgentRunReaderFixture run)
    {
        var after = Capture(run);
        Assert.Equal(before.Keys.OrderBy(path => path).ToArray(), after.Keys.OrderBy(path => path).ToArray());
        foreach (var (path, bytes) in before)
        {
            Assert.Equal(bytes, after[path]);
        }
    }
}
