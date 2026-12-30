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

        state.EndDecision(proposal, new AgentWorkbenchResult { Outcome = outcome, Message = "Decision result" });

        Assert.Equal(outcome == AgentWorkbenchOutcome.Succeeded ? string.Empty : "First reason", state.GetReason(First));
        Assert.Equal("Second reason", state.GetReason(Second));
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
