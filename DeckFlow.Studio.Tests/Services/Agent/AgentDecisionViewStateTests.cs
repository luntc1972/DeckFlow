using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests rejection drafts and their lifetime within a workbench page.</summary>
public sealed class AgentDecisionViewStateTests
{
    private static readonly string First = new('a', 64);
    private static readonly string Second = new('b', 64);

    /// <summary>Provides every decision outcome, including failures that must retain drafts.</summary>
    public static TheoryData<AgentWorkbenchOutcome> Outcomes
    {
        get
        {
            var outcomes = new TheoryData<AgentWorkbenchOutcome>();
            foreach (var outcome in Enum.GetValues<AgentWorkbenchOutcome>())
            {
                outcomes.Add(outcome);
            }

            return outcomes;
        }
    }

    /// <summary>Keeps a separate draft for each preview ID.</summary>
    [Fact]
    public void SetReason_TwoProposals_KeepsEachText()
    {
        var state = new AgentDecisionViewState();
        state.SetReason(First, "First reason");
        state.SetReason(Second, "Second reason");

        Assert.Equal("First reason", state.GetReason(First));
        Assert.Equal("Second reason", state.GetReason(Second));
        Assert.Empty(state.GetReason(new string('c', 64)));
        Assert.Empty(state.GetReason(null));
    }

    /// <summary>Clears only the decided proposal's draft after a success.</summary>
    [Theory]
    [MemberData(nameof(Outcomes))]
    public void EndDecision_Result_DropsReasonOnlyAfterSucceeded(AgentWorkbenchOutcome outcome)
    {
        var state = new AgentDecisionViewState();
        state.SetReason(First, "First reason");
        state.SetReason(Second, "Second reason");
        var proposal = new AgentWorkbenchProposal(First, "base", "candidate", [], [], true, false, default, "Proposal");

        state.BeginDecision(proposal);
        state.EndDecision(proposal, new AgentWorkbenchResult { Outcome = outcome, Message = "Decision result" });

        Assert.Equal(outcome == AgentWorkbenchOutcome.Succeeded ? string.Empty : "First reason", state.GetReason(First));
        Assert.Equal(outcome == AgentWorkbenchOutcome.Succeeded, state.IsClosed);
        Assert.Equal(outcome == AgentWorkbenchOutcome.Succeeded ? First : null, state.StoredPreviewId);
        Assert.Equal("Second reason", state.GetReason(Second));
    }

    /// <summary>Combines exit evidence and a read made after the call ended.</summary>
    [Theory]
    [InlineData(0, true, AgentStoredProposalStatus.Pending, null, "Stored", null)]
    [InlineData(0, false, AgentStoredProposalStatus.Pending, null, "Stored", null)]
    [InlineData(4, false, AgentStoredProposalStatus.Pending, null, "NotRead", null)]
    [InlineData(null, false, AgentStoredProposalStatus.Pending, null, "NotRead", null)]
    [InlineData(null, true, AgentStoredProposalStatus.Pending, null, "Unknown", "Studio could not see how this decision ended.")]
    [InlineData(null, true, AgentStoredProposalStatus.Applied, AgentProposalDecisionOutcome.Accepted, "Unknown", "Studio could not see how this decision ended.")]
    [InlineData(4, true, AgentStoredProposalStatus.Rejected, AgentProposalDecisionOutcome.RefusedByStore, "Recorded", null)]
    [InlineData(5, true, AgentStoredProposalStatus.Rejected, AgentProposalDecisionOutcome.RefusedByStore, "Recorded", null)]
    [InlineData(4, true, AgentStoredProposalStatus.Pending, null, "NotStored", "The decision was not stored.")]
    [InlineData(4, true, AgentStoredProposalStatus.Superseded, null, "NotStored", "The decision was not stored.")]
    [InlineData(1, true, AgentStoredProposalStatus.Rejected, AgentProposalDecisionOutcome.RejectedByOwner, "Recorded", null)]
    [InlineData(1, true, AgentStoredProposalStatus.Applied, AgentProposalDecisionOutcome.Accepted, "Recorded", null)]
    [InlineData(1, true, AgentStoredProposalStatus.Applied, null, "Recorded", null)]
    public void EndAwaitedDecision_EndTable_GivesValueAndSentence(int? exitCode, bool proposalsRead,
        AgentStoredProposalStatus status, AgentProposalDecisionOutcome? outcome, string expected, string? sentence)
    {
        var proposal = PendingProposal() with { Status = status, DecisionOutcome = outcome };
        var call = DecisionCall(exitCode);
        var state = AwaitDecision(proposal, call);

        var end = state.EndAwaitedDecision(call, proposalsRead, [proposal]);

        Assert.Equal(expected, end.ToString());
        Assert.Equal(sentence, AgentDecisionViewState.GetSentence(end));
    }

    /// <summary>Makes no claim when the read does not contain the relevant proposal.</summary>
    [Fact]
    public void EndAwaitedDecision_ProposalNotInTheSnapshot_ClaimsNothing()
    {
        var call = DecisionCall(4);
        var state = AwaitDecision(PendingProposal(), call);
        Assert.Equal(AgentDecisionViewState.DecisionEnd.NotRead,
            state.EndAwaitedDecision(call, true, [null!, PendingProposal(Second)]));
    }

    /// <summary>Completes every kind of wait and clears the draft only on success.</summary>
    [Theory]
    [InlineData(0, true, AgentStoredProposalStatus.Pending, "Stored")]
    [InlineData(4, false, AgentStoredProposalStatus.Pending, "NotRead")]
    [InlineData(null, true, AgentStoredProposalStatus.Pending, "Unknown")]
    [InlineData(4, true, AgentStoredProposalStatus.Pending, "NotStored")]
    [InlineData(1, true, AgentStoredProposalStatus.Applied, "Recorded")]
    public void EndAwaitedDecision_AnyValue_ForgetsAwaitedDecisionAndDropsReasonOnlyWhenStored(
        int? exitCode, bool proposalsRead, AgentStoredProposalStatus status, string expected)
    {
        var call = DecisionCall(exitCode);
        var proposal = PendingProposal() with { Status = status };
        var state = AwaitDecision(proposal, call);
        state.SetReason(First, "Draft");

        Assert.Equal(expected, state.EndAwaitedDecision(call, proposalsRead, [proposal]).ToString());
        Assert.False(state.HasAwaitedDecision);
        Assert.False(state.IsDecisionRunning);
        Assert.Null(state.EndedAwaitedCall);
        Assert.Equal(exitCode == 0 ? "" : "Draft", state.GetReason(First));
    }

    /// <summary>Awaits only the typed result indicating the original call is still running.</summary>
    [Theory]
    [InlineData(AgentWorkbenchOutcome.TimedOut, null, true)]
    [InlineData(AgentWorkbenchOutcome.TimedOut, AgentErrorCode.ObservationTimedOut, false)]
    [InlineData(AgentWorkbenchOutcome.Succeeded, null, false)]
    [InlineData(AgentWorkbenchOutcome.Rejected, null, false)]
    [InlineData(AgentWorkbenchOutcome.Stale, null, false)]
    public void EndDecision_Result_AwaitsOnlyACallThatIsStillRunning(
        AgentWorkbenchOutcome outcome, AgentErrorCode? error, bool awaits)
    {
        var state = new AgentDecisionViewState();
        var proposal = PendingProposal();
        state.BeginDecision(proposal);
        state.EndDecision(proposal, RunningResult(Guid.NewGuid()) with { Outcome = outcome, ErrorCode = error });
        Assert.Equal(awaits, state.HasAwaitedDecision);
        Assert.Equal(awaits, state.IsDecisionRunning);
    }

    /// <summary>Remembers an end received before the result.</summary>
    [Fact]
    public void NoteEndedCall_BeforeTheResult_IsTheEndOfTheAwaitedDecision()
    {
        var state = new AgentDecisionViewState();
        var call = DecisionCall();
        var proposal = PendingProposal();
        state.EnterRun(call.RunId.ToString());
        state.BeginDecision(proposal);
        state.NoteEndedCall(call);
        state.EndDecision(proposal, RunningResult(call.OperationId));
        Assert.Same(call, state.EndedAwaitedCall);
    }

    /// <summary>Ignores a different operation, command, or run.</summary>
    [Fact]
    public void NoteEndedCall_OtherOperationOrOtherCommand_IsNotItsEnd()
    {
        var call = DecisionCall();
        var state = new AgentDecisionViewState();
        var proposal = PendingProposal();
        state.EnterRun(call.RunId.ToString());
        state.BeginDecision(proposal);
        state.EndDecision(proposal, RunningResult(call.OperationId));
        state.NoteEndedCall(call with { OperationId = Guid.NewGuid() });
        state.NoteEndedCall(call with { Command = "status" });
        state.NoteEndedCall(call with { RunId = Guid.NewGuid() });
        Assert.Null(state.EndedAwaitedCall);
        Assert.True(state.HasAwaitedDecision);
    }

    /// <summary>Keeps the draft when the page discards a result.</summary>
    [Fact]
    public void EndDecision_ResultDropped_OnlyEndsTheRunningState()
    {
        var state = new AgentDecisionViewState();
        var proposal = PendingProposal();
        state.BeginDecision(proposal);
        state.SetReason(First, "Draft");
        state.EndDecision(proposal, null);
        Assert.False(state.IsDecisionRunning);
        Assert.Equal("Draft", state.GetReason(First));
    }

    /// <summary>Preserves the earlier click and its completion evidence.</summary>
    [Fact]
    public void EndDecision_SecondClickReturnsFirst_KeepsRunningStateAndEndedCalls()
    {
        var call = DecisionCall();
        var state = new AgentDecisionViewState();
        var first = PendingProposal();
        var second = PendingProposal(Second);
        state.EnterRun(call.RunId.ToString());
        state.BeginDecision(first);
        state.BeginDecision(second);
        state.NoteEndedCall(call);
        state.EndDecision(second, null);
        Assert.True(state.IsDecisionRunning);
        state.EndDecision(first, RunningResult(call.OperationId));
        Assert.Same(call, state.EndedAwaitedCall);
    }

    /// <summary>Keeps waiting for the first call through a subsequent click.</summary>
    [Fact]
    public void BeginDecision_WhileADecisionIsAwaited_KeepsIt()
    {
        var call = DecisionCall();
        var state = AwaitDecision(PendingProposal(), call);
        var second = PendingProposal(Second);
        state.BeginDecision(second);
        state.EndDecision(second, RunningResult(Guid.NewGuid()));
        Assert.Same(call, state.EndedAwaitedCall);
    }

    /// <summary>Forgets outstanding work and ignores a late result from the prior run.</summary>
    [Fact]
    public void EnterRun_OtherRun_DropsRunningAndAwaitedDecision()
    {
        var call = DecisionCall();
        var state = AwaitDecision(PendingProposal(), call);
        var earlier = PendingProposal(Second);
        state.BeginDecision(earlier);
        state.EnterRun(Guid.NewGuid().ToString());
        state.EndDecision(earlier, RunningResult(Guid.NewGuid()));
        Assert.False(state.IsDecisionRunning);
        Assert.False(state.HasAwaitedDecision);
        Assert.Null(state.EndedAwaitedCall);
    }

    /// <summary>Ends decision tracking while keeping drafts and the open reject form for the same run.</summary>
    [Fact]
    public void LeaveRunView_KeepsDraftsButDropsRunningAndAwaitedDecisions()
    {
        var call = DecisionCall();
        var state = AwaitDecision(PendingProposal(), call);
        var running = PendingProposal(Second);
        state.BeginDecision(running);
        state.SetReason(First, "First draft");
        state.SetReason(Second, "Second draft");
        state.IsReasonOpen = true;

        state.LeaveRunView();

        Assert.False(state.IsDecisionRunning);
        Assert.False(state.HasAwaitedDecision);
        Assert.Null(state.EndedAwaitedCall);
        Assert.Equal("First draft", state.GetReason(First));
        Assert.Equal("Second draft", state.GetReason(Second));
        Assert.True(state.IsReasonOpen);

        state.EnterRun(call.RunId.ToString());
        state.EndDecision(running, RunningResult(Guid.NewGuid()));

        Assert.False(state.IsDecisionRunning);
        Assert.Equal("First draft", state.GetReason(First));
        Assert.Equal("Second draft", state.GetReason(Second));
        Assert.True(state.IsReasonOpen);

        state.EnterRun(Guid.NewGuid().ToString());

        Assert.Empty(state.GetReason(First));
        Assert.Empty(state.GetReason(Second));
        Assert.False(state.IsReasonOpen);
    }

    /// <summary>Closes the card and clears only the successful proposal's draft.</summary>
    [Fact]
    public void EndDecision_Succeeded_ClosesAndNamesTheStoredProposal()
    {
        var state = new AgentDecisionViewState();
        var proposal = PendingProposal();
        state.SetReason(First, "Own draft");
        state.SetReason(Second, "Sibling draft");
        state.BeginDecision(proposal);

        state.EndDecision(proposal, AgentWorkbenchResult.Succeeded(Guid.NewGuid(), "Stored"));

        Assert.True(state.IsClosed);
        Assert.Equal(First, state.StoredPreviewId);
        Assert.Empty(state.GetReason(First));
        Assert.Equal("Sibling draft", state.GetReason(Second));

        var sibling = PendingProposal(Second);
        state.BeginDecision(sibling);
        state.EndDecision(sibling, null);
        Assert.True(state.IsClosed);
        Assert.Equal(First, state.StoredPreviewId);
    }

    /// <summary>Checks the closed state for every row of the awaited end table.</summary>
    [Theory]
    [InlineData(0, false, AgentStoredProposalStatus.Pending, "Stored")]
    [InlineData(4, false, AgentStoredProposalStatus.Pending, "NotRead")]
    [InlineData(null, true, AgentStoredProposalStatus.Rejected, "Unknown")]
    [InlineData(4, true, AgentStoredProposalStatus.Pending, "NotStored")]
    [InlineData(4, true, AgentStoredProposalStatus.Rejected, "Recorded")]
    public void EndAwaitedDecision_AnyValue_ClosesOnlyWhenStored(int? exitCode, bool read,
        AgentStoredProposalStatus status, string expected)
    {
        var proposal = PendingProposal();
        var call = DecisionCall(exitCode);
        var state = AwaitDecision(proposal, call);
        state.SetReason(First, "Draft");

        var end = state.EndAwaitedDecision(call, read, [proposal with { Status = status }]);

        Assert.Equal(expected, end.ToString());
        Assert.Equal(exitCode == 0, state.IsClosed);
        Assert.Equal(exitCode == 0 ? First : null, state.StoredPreviewId);
        Assert.Equal(exitCode == 0 ? "" : "Draft", state.GetReason(First));
    }

    /// <summary>Clears stored-decision state when the owner selects a proposal.</summary>
    [Fact]
    public void SelectProposal_AfterStoredDecision_EndsClosedStateAndStoredDecision()
    {
        var state = new AgentDecisionViewState();
        var proposal = PendingProposal();
        state.BeginDecision(proposal);
        state.EndDecision(proposal, AgentWorkbenchResult.Succeeded(Guid.NewGuid(), "Stored"));

        state.SelectProposal();

        Assert.False(state.IsClosed);
        Assert.Null(state.StoredPreviewId);
    }

    /// <summary>Keeps the closed state on reload and clears it on a run switch.</summary>
    [Fact]
    public void EnterRun_AfterStoredDecision_EndsBoth()
    {
        var state = new AgentDecisionViewState();
        var proposal = PendingProposal();
        state.EnterRun("first");
        state.BeginDecision(proposal);
        state.EndDecision(proposal, AgentWorkbenchResult.Succeeded(Guid.NewGuid(), "Stored"));

        state.EnterRun("first");
        Assert.True(state.IsClosed);
        Assert.Equal(First, state.StoredPreviewId);

        state.EnterRun("second");
        Assert.False(state.IsClosed);
        Assert.Null(state.StoredPreviewId);
    }

    private static AgentWorkbenchProposal PendingProposal(string? id = null) =>
        new(id ?? First, "base", "candidate", [], [], true, false, default, "Proposal")
        { Status = AgentStoredProposalStatus.Pending };

    private static AgentCliInFlightCall DecisionCall(int? exitCode = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "apply", default) { ExitCode = exitCode };

    private static AgentWorkbenchResult RunningResult(Guid operationId) =>
        AgentWorkbenchResult.TimedOut(operationId, "Still running") with { ErrorCode = null };

    private static AgentDecisionViewState AwaitDecision(AgentWorkbenchProposal proposal, AgentCliInFlightCall call)
    {
        var state = new AgentDecisionViewState();
        state.EnterRun(call.RunId.ToString());
        state.BeginDecision(proposal);
        state.EndDecision(proposal, RunningResult(call.OperationId));
        state.NoteEndedCall(call);
        return state;
    }

    /// <summary>Clears every draft and closes the field when the run changes.</summary>
    [Fact]
    public void EnterRun_OtherRun_DropsReasonsAndClosesField()
    {
        var state = new AgentDecisionViewState();
        state.EnterRun("first");
        state.SetReason(First, "First reason");
        state.SetReason(Second, "Second reason");
        state.IsReasonOpen = true;

        state.EnterRun("second");

        Assert.Empty(state.GetReason(First));
        Assert.Empty(state.GetReason(Second));
        Assert.False(state.IsReasonOpen);
    }

    /// <summary>Keeps the draft and open field when the same run reloads.</summary>
    [Fact]
    public void EnterRun_SameRun_KeepsReasonsAndOpenField()
    {
        var state = new AgentDecisionViewState();
        state.EnterRun("first");
        state.SetReason(First, "First reason");
        state.IsReasonOpen = true;

        state.EnterRun("first");

        Assert.Equal("First reason", state.GetReason(First));
        Assert.True(state.IsReasonOpen);
    }

    /// <summary>Uses the clicked evidence when the stored proposal changes or disappears.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetRefusedProposal_ProposalOfTheClickIsKept_WinsOverTheStoredOne(bool storedExists)
    {
        var state = new AgentDecisionViewState();
        var clicked = Proposal(First);
        var stored = storedExists ? clicked with { GoalsMetAfter = 2 } : null;
        state.KeepRefusedProposal(clicked);

        Assert.Same(clicked, state.GetRefusedProposal(Refusal(First), stored));
    }

    /// <summary>Uses the stored proposal when the click was for a different preview.</summary>
    [Fact]
    public void GetRefusedProposal_NothingKeptForThatPreview_ReturnsTheStoredOne()
    {
        var state = new AgentDecisionViewState();
        var stored = Proposal(First);
        state.KeepRefusedProposal(Proposal(Second));

        Assert.Same(stored, state.GetRefusedProposal(Refusal(First), stored));
    }

    /// <summary>Discards the clicked evidence when the owner leaves the refusal.</summary>
    [Fact]
    public void LeaveRefusal_KeptProposal_IsDropped()
    {
        var state = new AgentDecisionViewState();
        state.KeepRefusedProposal(Proposal(First));

        state.LeaveRefusal();

        Assert.Null(state.GetRefusedProposal(Refusal(First), null));
    }

    /// <summary>Reopens the stage while preserving evidence of a click that may still be running.</summary>
    [Fact]
    public void SelectProposal_ClosedState_EndsAndKeptProposalStays()
    {
        var state = new AgentDecisionViewState();
        var clicked = Proposal(First);
        state.KeepRefusedProposal(clicked);
        state.Close();

        state.SelectProposal();

        Assert.False(state.IsClosed);
        Assert.Same(clicked, state.GetRefusedProposal(Refusal(First), null));
    }

    /// <summary>Clears the clicked evidence and closed state when the run changes.</summary>
    [Fact]
    public void EnterRun_OtherRun_DropsKeptProposalAndClosedState()
    {
        var state = new AgentDecisionViewState();
        state.EnterRun("first");
        state.KeepRefusedProposal(Proposal(First));
        state.Close();

        state.EnterRun("second");

        Assert.False(state.IsClosed);
        Assert.Null(state.GetRefusedProposal(Refusal(First), null));
    }

    /// <summary>Preserves the clicked evidence and closed state when the same run reloads.</summary>
    [Fact]
    public void EnterRun_SameRun_KeepsBoth()
    {
        var state = new AgentDecisionViewState();
        var clicked = Proposal(First);
        state.EnterRun("first");
        state.KeepRefusedProposal(clicked);
        state.Close();

        state.EnterRun("first");

        Assert.True(state.IsClosed);
        Assert.Same(clicked, state.GetRefusedProposal(Refusal(First), null));
    }

    private static AgentWorkbenchProposal Proposal(string previewId) =>
        new(previewId, "base", "candidate", [], [], true, false, default, "Proposal");

    private static AgentDecisionRefusal Refusal(string previewId)
    {
        Assert.True(AgentPreviewId.TryParse(previewId, out var id));
        return new(id, AgentWorkbenchOutcome.Stale, "The proposal changed.");
    }
}
