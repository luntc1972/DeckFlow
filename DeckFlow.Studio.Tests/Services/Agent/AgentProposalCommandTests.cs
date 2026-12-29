using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies the Studio invocation contract for proposal decisions.</summary>
public sealed class AgentProposalCommandTests
{
    private static readonly Guid RunId = Guid.NewGuid();
    private static readonly Guid OperationId = Guid.NewGuid();
    private static readonly string PreviewId = new('a', 64);
    private static readonly string PreviewHash = new('b', 64);

    /// <summary>Passes the preview ID and expected content hash as separate arguments.</summary>
    [Fact]
    public void Apply_ValidInput_BuildsArguments()
    {
        var invocation = AgentCliCommands.Apply(RunId, PreviewId, PreviewHash, OperationId);

        Assert.Equal(new[] { "agent", "apply", RunId.ToString("D"), PreviewId, "--expected-preview-hash", PreviewHash },
            invocation.Arguments);
    }

    /// <summary>Passes the literal reason as one argument after the separator.</summary>
    [Fact]
    public void Reject_ValidInput_PutsReasonAfterDoubleDash()
    {
        const string reason = "-- Keep \"this\" instead.\n";

        var invocation = AgentCliCommands.Reject(RunId, PreviewId, PreviewHash, reason, OperationId);

        Assert.Equal(
            new[] { "agent", "reject", RunId.ToString("D"), PreviewId, "--expected-preview-hash", PreviewHash, "--", reason },
            invocation.Arguments);
    }

    /// <summary>Classifies both decisions as mutating calls without a deadline or stdin payload.</summary>
    [Theory]
    [InlineData("apply")]
    [InlineData("reject")]
    public void Decision_IsMutatingCallWithoutTimeout(string command)
    {
        var invocation = command == "apply"
            ? AgentCliCommands.Apply(RunId, PreviewId, PreviewHash, OperationId)
            : AgentCliCommands.Reject(RunId, PreviewId, PreviewHash, "Keep the original deck.", OperationId);

        Assert.Equal(AgentCliCallKind.Mutating, invocation.Kind);
        Assert.Equal(AgentCliEnvelopeFamily.Agent, invocation.Family);
        Assert.Equal(command, invocation.ExpectedCommand);
        Assert.Equal(RunId, invocation.RunId);
        Assert.Equal(OperationId, invocation.OperationId);
        Assert.Null(invocation.Stdin);
        Assert.Null(invocation.Timeout);
    }

    /// <summary>Requires a run ID, preview ID, and content hash for both decisions.</summary>
    [Fact]
    public void Decision_EmptyRunPreviewOrHash_Throws()
    {
        const string reason = "Keep the original deck.";

        Assert.Throws<ArgumentException>("runId",
            () => AgentCliCommands.Apply(Guid.Empty, PreviewId, PreviewHash, OperationId));
        Assert.Throws<ArgumentException>("runId",
            () => AgentCliCommands.Reject(Guid.Empty, PreviewId, PreviewHash, reason, OperationId));
        Assert.Throws<ArgumentException>("previewId",
            () => AgentCliCommands.Apply(RunId, "", PreviewHash, OperationId));
        Assert.Throws<ArgumentException>("previewId",
            () => AgentCliCommands.Reject(RunId, "", PreviewHash, reason, OperationId));
        Assert.Throws<ArgumentException>("previewHash",
            () => AgentCliCommands.Apply(RunId, PreviewId, "", OperationId));
        Assert.Throws<ArgumentException>("previewHash",
            () => AgentCliCommands.Reject(RunId, PreviewId, "", reason, OperationId));
    }
}
