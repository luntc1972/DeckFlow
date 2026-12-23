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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Init_BlankSpecPath_ThrowsForSpecPath(string? specPath)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() =>
            AgentCliCommands.Init(specPath!, Path.GetFullPath("budget.json"), Guid.NewGuid(), AgentCliLimits.Default));

        Assert.Equal("specPath", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Init_BlankBudgetPath_ThrowsForBudgetPath(string? budgetPath)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() =>
            AgentCliCommands.Init(Path.GetFullPath("spec.json"), budgetPath!, Guid.NewGuid(), AgentCliLimits.Default));

        Assert.Equal("budgetPath", exception.ParamName);
    }

    [Fact]
    public void Init_EmptyOperationId_ThrowsForOperationId()
    {
        Assert.Throws<ArgumentException>("operationId", () =>
            AgentCliCommands.Init(Path.GetFullPath("spec.json"), Path.GetFullPath("budget.json"),
                Guid.Empty, AgentCliLimits.Default));
    }

    [Fact]
    public void Init_RelativeSpecPath_ThrowsForSpecPath()
    {
        Assert.Throws<ArgumentException>("specPath", () =>
            AgentCliCommands.Init("spec.json", Path.GetFullPath("budget.json"), Guid.NewGuid(), AgentCliLimits.Default));
    }

    [Fact]
    public void Init_RelativeBudgetPath_ThrowsForBudgetPath()
    {
        Assert.Throws<ArgumentException>("budgetPath", () =>
            AgentCliCommands.Init(Path.GetFullPath("spec.json"), "budget.json", Guid.NewGuid(), AgentCliLimits.Default));
    }
}
