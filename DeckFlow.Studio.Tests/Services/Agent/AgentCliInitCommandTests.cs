using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies the Studio invocation contract for agent init.</summary>
public sealed class AgentCliInitCommandTests
{
    /// <summary>Preserves input paths as separate arguments and expects an assigned run ID.</summary>
    [Fact]
    public void Init_InputFilePaths_BuildsMutatingInvocation()
    {
        var specPath = Path.GetFullPath("run spec.json");
        var budgetPath = Path.GetFullPath("run budget.json");
        var operationId = Guid.NewGuid();

        var invocation = AgentCliCommands.Init(specPath, budgetPath, operationId, AgentCliLimits.Default);

        Assert.Equal(new[] { "agent", "init", specPath, budgetPath }, invocation.Arguments);
        Assert.Equal(AgentCliCallKind.Mutating, invocation.Kind);
        Assert.Equal(AgentCliEnvelopeFamily.Agent, invocation.Family);
        Assert.Equal("init", invocation.ExpectedCommand);
        Assert.Equal(operationId, invocation.OperationId);
        Assert.Null(invocation.RunId);
        Assert.Null(invocation.Stdin);
        Assert.Null(invocation.Timeout);
        Assert.True(invocation.ExpectsAssignedRunId);
    }
}
