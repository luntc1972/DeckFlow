using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises proposal rounds and decision attribution without reading a run.</summary>
public sealed class AgentProposalRoundTests
{
    private const string EvaluationReason = "Candidate evaluation reason.";
    private static readonly Guid Base = Guid.NewGuid();
    private static readonly Guid Current = Guid.NewGuid();

    /// <summary>An empty proposal set has no round or decision.</summary>
    [Fact]
    public void Build_NoProposals_IsEmpty()
    {
        var result = Build();

        Assert.Empty(result.PreviewIds);
        Assert.Empty(result.SupersededByLabels);
        Assert.Null(result.LastDecision);
    }

    /// <summary>A proposal on the current revision takes precedence over older pending proposals.</summary>
    [Fact]
    public void Build_PendingOnCurrentBase_AreTheRound()
    {
        var old = Proposal(Base);
        var pending = Proposal(Current);

        Assert.Equal(pending.Preview.PreviewId, Assert.Single(Build(old, pending).PreviewIds));
    }

    /// <summary>A superseded sibling remains in the round after an accept.</summary>
    [Fact]
    public void Build_AfterAccept_ShowsSiblingsAsSuperseded()
    {
        var accepted = Applied(Base, Current);
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);

        var result = Build(accepted, sibling);

        Assert.Equal(sibling.Preview.PreviewId, Assert.Single(result.PreviewIds));
        Assert.Contains(sibling.Preview.PreviewId, result.SupersededByLabels.Keys);
        Assert.Equal(AgentProposalDecisionOutcome.Accepted, result.LastDecision!.Outcome);
    }

    /// <summary>A superseded sibling names the accepted candidate even when current has moved again.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Build_AfterAccept_SiblingsNameTheAcceptedRevision(bool recorded)
    {
        var earlier = Applied(Base, Guid.NewGuid());
        var accepted = Applied(Base, Guid.NewGuid());
        accepted = accepted with { Decision = recorded ? Record(AgentOperation.Apply, accepted, 1) : null };
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var result = AgentProposalRound.Build([earlier, accepted, sibling], AgentMode.Tune, Current,
            id => id == accepted.Preview.CandidateRevisionId ? "Revision 3" : "Revision 2");

        Assert.Equal("Revision 3", result.SupersededByLabels[sibling.Preview.PreviewId]);
        Assert.Equal(recorded ? "Revision 3" : "Revision 2", result.LastDecision!.NewRevisionLabel);
    }

    /// <summary>A moved base without an accepted sibling points to the current revision.</summary>
    [Fact]
    public void Build_BaseMovedWithoutAcceptedSibling_NamesTheCurrentRevision()
    {
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);

        Assert.Equal(Label(Current), Build(sibling).SupersededByLabels[sibling.Preview.PreviewId]);
    }

    /// <summary>An apply on another base cannot supply a superseding revision label.</summary>
    [Fact]
    public void Build_SupersededWithApplyOnOtherBaseOnly_NamesTheCurrentRevision()
    {
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var applied = Applied(Guid.NewGuid(), Guid.NewGuid());

        var result = Build(sibling, applied);

        Assert.Equal(Label(Current), result.SupersededByLabels[sibling.Preview.PreviewId]);
    }

    /// <summary>Finishing after an accept preserves the earlier superseding revision.</summary>
    [Fact]
    public void Build_FinishedRunAfterAccept_KeepsAcceptedRevisionLabel()
    {
        var accepted = Applied(Base, Guid.NewGuid());
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var result = Build(accepted, sibling);

        var acceptedLabel = Label(accepted.Preview.CandidateRevisionId);
        Assert.Equal(acceptedLabel, result.SupersededByLabels[sibling.Preview.PreviewId]);
        Assert.Equal(acceptedLabel, result.LastDecision!.NewRevisionLabel);
    }

    /// <summary>Finishing on the same revision does not give the superseded proposal a revision label.</summary>
    [Fact]
    public void Build_FinishedRunWithoutAccept_HasNoRevisionLabel()
    {
        var sibling = Proposal(Current, AgentStoredProposalStatus.Superseded);

        Assert.Null(Build(sibling).SupersededByLabels[sibling.Preview.PreviewId]);
    }

    /// <summary>Analyze proposals never name a superseding revision.</summary>
    [Fact]
    public void Build_AnalyzeRunOtherVersion_HasNoRevisionLabel()
    {
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var result = AgentProposalRound.Build([sibling], AgentMode.Analyze, Current, Label);

        Assert.Null(result.SupersededByLabels[sibling.Preview.PreviewId]);
    }

    /// <summary>The newest undecided source supplies the fallback base even when stale.</summary>
    [Fact]
    public void Build_StaleProposalWithoutAnyApply_IsTheRound()
    {
        var older = Proposal(Guid.NewGuid());
        var stale = Proposal(Base);

        var result = Build(older, stale);

        Assert.Equal(stale.Preview.PreviewId, Assert.Single(result.PreviewIds));
        Assert.Empty(result.SupersededByLabels);
    }

    /// <summary>A proposal on the accepted revision starts a new round.</summary>
    [Fact]
    public void Build_NewProposalAfterAccept_DropsOldRound()
    {
        var accepted = Applied(Base, Current);
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var pending = Proposal(Current);

        Assert.Equal(pending.Preview.PreviewId, Assert.Single(Build(accepted, sibling, pending).PreviewIds));
    }

    /// <summary>A second accept keeps only the undecided siblings of that accept in the round.</summary>
    [Fact]
    public void Build_SecondAcceptOnNewRevision_DoesNotBringBackTheFirstRound()
    {
        var first = Applied(Base, Guid.NewGuid());
        var second = Applied(first.Preview.CandidateRevisionId, Current);
        second = second with { Decision = Record(AgentOperation.Apply, second, 1) };
        var sibling = Proposal(second.Preview.BaseRevisionId, AgentStoredProposalStatus.Superseded);
        var olderSibling = Proposal(Base, AgentStoredProposalStatus.Superseded);

        var result = Build(first, second, sibling, olderSibling);

        Assert.Equal(sibling.Preview.PreviewId, Assert.Single(result.PreviewIds));
    }

    /// <summary>Recorded apply times determine the round even when sources arrive out of order.</summary>
    [Fact]
    public void Build_TwoAppliesStoredOutOfOrder_UsesTheLaterOne()
    {
        var earlier = Applied(Base, Guid.NewGuid());
        var later = Applied(earlier.Preview.CandidateRevisionId, Current);
        later = later with { Decision = Record(AgentOperation.Apply, later, 1) };
        var earlierSibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var laterSibling = Proposal(later.Preview.BaseRevisionId, AgentStoredProposalStatus.Superseded);

        var result = Build(later, earlier, laterSibling, earlierSibling);

        Assert.Equal(laterSibling.Preview.PreviewId, Assert.Single(result.PreviewIds));
    }

    /// <summary>A locally applied source without a record takes precedence over recorded applies.</summary>
    [Fact]
    public void Build_AppliedWithoutRecord_IsTheLastApplied()
    {
        var recorded = Applied(Base, Guid.NewGuid());
        var unrecorded = Proposal(recorded.Preview.CandidateRevisionId, AgentStoredProposalStatus.Applied, Current);
        var recordedSibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var unrecordedSibling = Proposal(unrecorded.Preview.BaseRevisionId, AgentStoredProposalStatus.Superseded);

        var result = Build(unrecorded, recorded, unrecordedSibling, recordedSibling);

        Assert.Equal(unrecordedSibling.Preview.PreviewId, Assert.Single(result.PreviewIds));
    }

    /// <summary>An empty current round does not reopen an older round.</summary>
    [Fact]
    public void Build_NewRoundFullyDecided_DoesNotReopenOldRound()
    {
        var accepted = Applied(Base, Current);
        var sibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var rejected = Rejected(Current, "No.", seconds: 1);

        Assert.Empty(Build(accepted, sibling, rejected).PreviewIds);
    }

    /// <summary>Rejecting one proposal leaves the alternatives in the same round.</summary>
    [Fact]
    public void Build_AfterReject_KeepsOtherPendingProposals()
    {
        var rejected = Rejected(Current, "No.");
        var pending = Proposal(Current);

        Assert.Equal(pending.Preview.PreviewId, Assert.Single(Build(rejected, pending).PreviewIds));
    }

    /// <summary>A round includes all four alternatives on its base.</summary>
    [Fact]
    public void Build_MoreThanThreeUndecided_KeepsAll()
    {
        var proposals = Enumerable.Range(0, 4).Select(_ => Proposal(Current)).ToArray();

        Assert.True(Build(proposals).PreviewIds.SetEquals(proposals.Select(source => source.Preview.PreviewId)));
    }

    /// <summary>After rollback, proposals on the restored current base take precedence.</summary>
    [Fact]
    public void Build_AfterRollback_ShowsUndecidedProposalsOfThatBase()
    {
        var appliedLater = Applied(Base, Guid.NewGuid());
        var laterSibling = Proposal(Base, AgentStoredProposalStatus.Superseded);
        var restoredSibling = Proposal(Current);

        Assert.Equal(restoredSibling.Preview.PreviewId,
            Assert.Single(Build(restoredSibling, appliedLater, laterSibling).PreviewIds));
    }

    /// <summary>A normal rejection preserves the owner's rationale and recorded time.</summary>
    [Fact]
    public void LastDecision_OwnerReject_HasReason()
    {
        var rejected = Rejected(Current, "Use another card.");

        var decision = Build(rejected).LastDecision!;

        Assert.Equal(AgentProposalDecisionOutcome.RejectedByOwner, decision.Outcome);
        Assert.Equal("Use another card.", decision.Reason);
        Assert.Equal(rejected.Decision!.RecordedAt, decision.DecidedAt);
        Assert.Null(decision.NewRevisionLabel);
    }

    /// <summary>A refusal code identifies the store regardless of the wording.</summary>
    [Fact]
    public void LastDecision_RefusalCode_IsTheStore()
    {
        var refused = Rejected(Current, "The sealed deadline has expired.", AgentErrorCode.DeadlineExpired);

        Assert.Equal(AgentProposalDecisionOutcome.RefusedByStore, Build(refused).LastDecision!.Outcome);
    }

    /// <summary>Exact store wording without a refusal code leaves the author unknown.</summary>
    [Theory]
    [InlineData("The preview's base is no longer the current revision.")]
    [InlineData("Apply failed with DeadlineExpired.")]
    [InlineData("Apply failed with BudgetExhausted.")]
    [InlineData("Apply failed with InvalidRunInput.")]
    [InlineData(EvaluationReason)]
    public void LastDecision_StoreTextWithoutCode_NamesNobody(string reason)
    {
        var decision = Build(Rejected(Current, reason)).LastDecision!;

        Assert.Equal(AgentProposalDecisionOutcome.RejectedUnknownOrigin, decision.Outcome);
        Assert.Equal(reason, decision.Reason);
    }

    /// <summary>A prefix shared with store wording does not change attribution.</summary>
    [Fact]
    public void LastDecision_OwnerReasonStartsLikeStoreText_IsTheOwner()
    {
        var rejected = Rejected(Current, "Apply failed with my other deck too.");

        Assert.Equal(AgentProposalDecisionOutcome.RejectedByOwner, Build(rejected).LastDecision!.Outcome);
    }

    /// <summary>Later rollback and finish records do not replace the latest apply or reject.</summary>
    [Theory]
    [InlineData(AgentOperation.Rollback, true)]
    [InlineData(AgentOperation.Finish, false)]
    public void LastDecision_RollbackOrFinishLast_ShowsLastApplyOrReject(AgentOperation operation, bool applyLast)
    {
        var applied = Applied(Base, Current);
        var rejected = Rejected(Current, "Owner declined.", seconds: applyLast ? -1 : 1);
        var other = Proposal(Current, AgentStoredProposalStatus.Rejected);
        other = other with { Decision = Record(operation, other, 2) };

        var decision = Build(rejected, applied, other).LastDecision!;

        Assert.Equal(applyLast ? AgentProposalDecisionOutcome.Accepted : AgentProposalDecisionOutcome.RejectedByOwner,
            decision.Outcome);
        Assert.Equal((applyLast ? applied : rejected).Decision!.RecordedAt, decision.DecidedAt);
    }

    private static (HashSet<AgentPreviewId> PreviewIds, Dictionary<AgentPreviewId, string?> SupersededByLabels,
        AgentLastDecision? LastDecision) Build(params AgentProposalSource[] sources) =>
        AgentProposalRound.Build(sources, AgentMode.Tune, Current, Label);

    private static string Label(Guid id) => $"Revision {id:N}";

    private static AgentProposalSource Proposal(Guid revision, AgentStoredProposalStatus status = AgentStoredProposalStatus.Pending,
        Guid? candidate = null)
    {
        Assert.True(AgentPreviewId.TryParse(Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), out var id));
        return new(new AgentProposalPreview
        {
            PreviewId = id,
            BaseRevisionId = revision,
            CandidateRevisionId = candidate ?? Guid.NewGuid(),
            Evaluation = new() { Decision = AgentEvaluationDecision.Accepted, Reason = EvaluationReason }
        }, new() { BaseRevisionId = revision }, new Dictionary<Guid, string>(), null, status, null);
    }

    private static AgentProposalSource Applied(Guid revision, Guid candidate)
    {
        var source = Proposal(revision, AgentStoredProposalStatus.Applied, candidate);
        return source with { Decision = Record(AgentOperation.Apply, source, 0) };
    }

    private static AgentProposalSource Rejected(Guid revision, string reason, AgentErrorCode? refusal = null, int seconds = 0)
    {
        var source = Proposal(revision, AgentStoredProposalStatus.Rejected);
        var decision = Record(AgentOperation.Reject, source, seconds);
        return source with { Decision = decision with { Rationale = reason, RefusalCode = refusal } };
    }

    private static AgentRunDecision Record(AgentOperation operation, AgentProposalSource source, int seconds) => new()
    {
        Operation = operation,
        RevisionId = source.Preview.CandidateRevisionId,
        CurrentRevisionId = operation == AgentOperation.Apply ? source.Preview.CandidateRevisionId : source.Preview.BaseRevisionId,
        RecordedAt = DateTimeOffset.UnixEpoch.AddSeconds(seconds)
    };
}
