using Bunit;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks initialization status announcements and failure details.</summary>
public sealed class AgentRunInitializeTests : BunitContext
{
    [Fact]
    public void Render_InitializationStarts_UpdatesExistingStatus()
    {
        var draft = new AgentRunDraftState();
        var status = Render<RunInitializeStatus>(parameters => parameters.Add(p => p.Draft, draft));

        Assert.Empty(status.Find("[role='status']").TextContent);
        Assert.Empty(status.FindAll("[role='alert']"));

        draft.InitializePhase = AgentRunInitializePhase.Initializing;
        status.Render(parameters => parameters.Add(p => p.Draft, draft));

        Assert.Equal("Initializing the run. This can take a few minutes. Do not start it again.",
            status.Find("[role='status']").TextContent);
        Assert.Empty(status.FindAll("[role='alert']"));
    }

    [Fact]
    public void Render_UnknownWithoutErrorReply_HidesStoredFailureAndShowsWaitWording()
    {
        var operationId = Guid.NewGuid();
        var draft = new AgentRunDraftState
        {
            InitializePhase = AgentRunInitializePhase.Unknown,
            InitializeResult = new(AgentRunInitializationKind.Unknown, null,
                AgentWorkbenchOutcome.ExecutionFailure, "Initialization result.", operationId, false),
            InitializeFailure = new("The CLI reported an error.", "init_error", operationId, [])
        };
        var status = Render<RunInitializeStatus>(parameters => parameters.Add(p => p.Draft, draft));
        var alerts = status.FindAll("[role='alert']");

        Assert.DoesNotContain(alerts, candidate => candidate.TextContent.Contains("Error code: init_error"));
        var alert = Assert.Single(alerts);
        Assert.Equal("It may still be running. Wait, then check the run library before you try again. Trying again can create a second run.",
            alert.QuerySelectorAll("p")[1].TextContent);
    }

    [Fact]
    public void Render_UnknownWithErrorReply_ShowsCheckWordingThenFailure()
    {
        var operationId = Guid.NewGuid();
        var draft = new AgentRunDraftState
        {
            InitializePhase = AgentRunInitializePhase.Unknown,
            InitializeResult = new(AgentRunInitializationKind.Unknown, Guid.NewGuid(),
                AgentWorkbenchOutcome.ExecutionFailure, "Initialization result.", operationId, true),
            InitializeFailure = new("The CLI reported an error.", "init_error", operationId, [])
        };
        var status = Render<RunInitializeStatus>(parameters => parameters.Add(p => p.Draft, draft));
        var alerts = status.FindAll("[role='alert']");

        Assert.Equal(2, alerts.Count);
        Assert.Contains("Studio does not know whether the run was created.", alerts[0].TextContent);
        Assert.Equal("Check the run library before you try again. Trying again can create a second run.",
            alerts[0].QuerySelectorAll("p")[1].TextContent);
        Assert.Contains("The CLI reported an error.", alerts[1].TextContent);
        Assert.Contains("init_error", alerts[1].TextContent);
        Assert.Contains("Error code: init_error", alerts[1].TextContent);
        Assert.Contains(operationId.ToString(), alerts[1].TextContent);
    }

    [Fact]
    public void Render_FailedWithStoredFailure_ShowsNoticeThenRetryInstructions()
    {
        var draft = new AgentRunDraftState
        {
            InitializePhase = AgentRunInitializePhase.Failed,
            InitializeFailure = new("The CLI could not start.", "start_failed", Guid.NewGuid(), [])
        };
        var status = Render<RunInitializeStatus>(parameters => parameters.Add(p => p.Draft, draft));
        var alert = status.Find("[role='alert']");

        Assert.Contains("The CLI could not start.", alert.TextContent);
        Assert.Equal("No run was created. Fix the problem shown above, then select Initialize run again.",
            alert.NextElementSibling?.TextContent);
        Assert.Empty(status.FindAll("input, button"));
    }
}
