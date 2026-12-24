using Bunit;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Tests;

public sealed class AgentRunInitializeStatusTests : BunitContext
{
    [Fact]
    public void Render_UnknownWithErrorReplyAndNoStoredFailure_ShowsFailureNotice()
    {
        var draft = new AgentRunDraftState
        {
            InitializePhase = AgentRunInitializePhase.Unknown,
            InitializeResult = new(AgentRunInitializationKind.Unknown, null,
                AgentWorkbenchOutcome.ExecutionFailure, "The CLI reported an error.", Guid.NewGuid(), true)
        };

        var status = Render<RunInitializeStatus>(parameters => parameters.Add(p => p.Draft, draft));

        Assert.Contains(status.FindAll("[role='alert']"), alert =>
            alert.TextContent.Contains("The CLI reported an error.", StringComparison.Ordinal));
    }
}
