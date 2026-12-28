using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies status and decision selection from a run snapshot.</summary>
public sealed class AgentProposalStatusRuleTests
{
    private static readonly Guid BaseId = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid CandidateId = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid OtherId = new("00000000-0000-0000-0000-000000000003");

    /// <summary>An absent decision list leaves a proposal on the current base pending.</summary>
    [Fact]
    public void Status_NoDecisionAndCurrentBase_IsPending()
    {
        var state = Run(BaseId) with { Decisions = null! };

        AssertStatus(AgentStoredProposalStatus.Pending, state);
    }

    /// <summary>An undecided proposal on an older base is superseded.</summary>
    [Fact]
    public void Status_NoDecisionAndOlderBase_IsSuperseded()
    {
        AssertStatus(AgentStoredProposalStatus.Superseded, Run(OtherId));
    }

    /// <summary>Finalization supersedes an undecided proposal even on the current base.</summary>
    [Fact]
    public void Status_FinalizedRunWithoutDecision_IsSuperseded()
    {
        var state = Run(BaseId) with
        {
            Finalization = new AgentRunFinalization
            {
                SelectedRevisionId = BaseId,
                DeckHash = "deck",
                FinalizedAt = DateTimeOffset.UnixEpoch
            }
        };

        AssertStatus(AgentStoredProposalStatus.Superseded, state);
    }

    /// <summary>An undecided proposal on another version is superseded in Analyze mode.</summary>
    [Fact]
    public void Status_AnalyzeRunAndOtherVersion_IsSuperseded()
    {
        var state = Run(OtherId);
        state = state with { RunSpec = state.RunSpec with { Mode = AgentMode.Analyze } };

        AssertStatus(AgentStoredProposalStatus.Superseded, state);
    }

    /// <summary>The last Apply decides the outcome even if a Reject follows it.</summary>
    [Fact]
    public void Status_ApplyThenReject_StaysApplied()
    {
        var firstApply = Decision(AgentOperation.Apply, CandidateId, CandidateId);
        var lastApply = firstApply with { Rationale = "Applied again." };
        var reject = Decision(AgentOperation.Reject, CandidateId, CandidateId);

        AssertStatus(AgentStoredProposalStatus.Applied, Run(CandidateId, firstApply, lastApply, reject), lastApply);
    }

    /// <summary>A refused rollback records a Reject against its target without undoing the target's Apply.</summary>
    [Fact]
    public void Status_RefusedRollbackToAppliedRevision_StaysApplied()
    {
        var apply = Decision(AgentOperation.Apply, CandidateId, CandidateId);
        var laterApply = Decision(AgentOperation.Apply, OtherId, OtherId);
        var refusedRollback = Decision(AgentOperation.Reject, CandidateId, OtherId);

        AssertStatus(AgentStoredProposalStatus.Applied, Run(OtherId, apply, laterApply, refusedRollback), apply);
    }

    /// <summary>An Apply decides the outcome when an older run recorded a Reject first.</summary>
    [Fact]
    public void Status_RejectThenApplyInOlderRunFile_IsApplied()
    {
        var reject = Decision(AgentOperation.Reject, CandidateId, BaseId);
        var apply = Decision(AgentOperation.Apply, CandidateId, CandidateId);

        AssertStatus(AgentStoredProposalStatus.Applied, Run(CandidateId, reject, apply), apply);
    }

    /// <summary>With no Apply, the last matching Reject decides the outcome and null entries are ignored.</summary>
    [Fact]
    public void Status_TwoRejects_ReturnsTheLast()
    {
        var first = Decision(AgentOperation.Reject, CandidateId, BaseId);
        var last = first with { Rationale = "Rejected again." };

        AssertStatus(AgentStoredProposalStatus.Rejected, Run(BaseId, first, last, null!), last);
    }

    /// <summary>Returning to the base makes an undecided proposal pending again.</summary>
    [Fact]
    public void Status_RollbackToBase_MakesUndecidedProposalPendingAgain()
    {
        var apply = Decision(AgentOperation.Apply, OtherId, OtherId);
        var rollback = Decision(AgentOperation.Rollback, OtherId, BaseId);
        var moved = Run(OtherId, apply);
        var restored = moved with { CurrentRevisionId = BaseId, Decisions = [apply, rollback] };

        AssertStatus(AgentStoredProposalStatus.Superseded, moved);
        AssertStatus(AgentStoredProposalStatus.Pending, restored);
    }

    /// <summary>A rejection leaves another undecided candidate on the same base pending.</summary>
    [Fact]
    public void Status_OtherCandidateRejected_KeepsUndecidedCandidatePending()
    {
        var rejection = Decision(AgentOperation.Reject, OtherId, BaseId);

        AssertStatus(AgentStoredProposalStatus.Pending, Run(BaseId, rejection));
    }

    private static AgentRunState Run(Guid currentRevisionId, params AgentRunDecision[] decisions) =>
        new()
        {
            RunId = Guid.Empty,
            RunSpec = new AgentRunSpec { Mode = AgentMode.Trim },
            CurrentRevisionId = currentRevisionId,
            Decisions = decisions
        };

    private static AgentRunDecision Decision(AgentOperation operation, Guid revisionId, Guid currentRevisionId) =>
        new()
        {
            Operation = operation,
            RevisionId = revisionId,
            CurrentRevisionId = currentRevisionId,
            RecordedAt = DateTimeOffset.UnixEpoch
        };

    private static void AssertStatus(AgentStoredProposalStatus expected, AgentRunState state, AgentRunDecision? decision = null)
    {
        var actual = AgentProposalStatusRule.Status(state, BaseId, CandidateId);

        Assert.Equal(expected, actual.Status);
        Assert.Same(decision, actual.Decision);
    }
}
