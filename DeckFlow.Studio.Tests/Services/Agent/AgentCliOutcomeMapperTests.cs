using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentCliOutcomeMapperTests
{
    private const string CommaSeparatedCode = "UnsupportedHardCriterion, UserAuthorizationRequired";

    [Theory]
    [InlineData(0, true, null, AgentWorkbenchOutcome.Succeeded, null)]
    [InlineData(6, true, null, AgentWorkbenchOutcome.ExecutionFailure, null)]
    [InlineData(0, false, null, AgentWorkbenchOutcome.ExecutionFailure, null)]
    [InlineData(2, false, "MalformedInput", AgentWorkbenchOutcome.MalformedInput, null)]
    [InlineData(4, false, "StaleRevision", AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision)]
    [InlineData(4, false, "ObservationCancelled", AgentWorkbenchOutcome.Cancelled, AgentErrorCode.ObservationCancelled)]
    [InlineData(4, false, "ObservationTimedOut", AgentWorkbenchOutcome.TimedOut, AgentErrorCode.ObservationTimedOut)]
    [InlineData(4, false, "UnsupportedGoal", AgentWorkbenchOutcome.Rejected, AgentErrorCode.UnsupportedGoal)]
    [InlineData(4, false, "unknown", AgentWorkbenchOutcome.Rejected, null)]
    [InlineData(4, false, "unsupportedGoal", AgentWorkbenchOutcome.Rejected, null)]
    [InlineData(4, false, "17", AgentWorkbenchOutcome.Rejected, null)]
    [InlineData(4, false, CommaSeparatedCode, AgentWorkbenchOutcome.Rejected, null)]
    [InlineData(5, false, "BudgetExhausted", AgentWorkbenchOutcome.Exhausted, AgentErrorCode.BudgetExhausted)]
    [InlineData(5, false, "DeadlineExpired", AgentWorkbenchOutcome.Exhausted, AgentErrorCode.DeadlineExpired)]
    [InlineData(5, false, "UnsupportedGoal", AgentWorkbenchOutcome.ExecutionFailure, null)]
    [InlineData(6, false, "ExecutionFailure", AgentWorkbenchOutcome.ExecutionFailure, null)]
    [InlineData(3, false, null, AgentWorkbenchOutcome.ExecutionFailure, null)]
    [InlineData(null, false, null, AgentWorkbenchOutcome.ExecutionFailure, null)]
    public void Map_AgentReply_ReturnsExpectedOutcome(
        int? exitCode, bool ok, string? errorCode, AgentWorkbenchOutcome outcome, AgentErrorCode? expectedCode)
    {
        var parsed = Reply(AgentCliEnvelopeFamily.Agent, ok, errorCode);

        Assert.Equal(new AgentCliMappedOutcome(outcome, expectedCode), AgentCliOutcomeMapper.Map(parsed, exitCode));
    }

    [Fact]
    public void Map_CommaSeparatedErrorCode_ReturnsRejectedWithNullCode()
    {
        var parsed = Reply(AgentCliEnvelopeFamily.Agent, false, CommaSeparatedCode);

        Assert.Equal(new AgentCliMappedOutcome(AgentWorkbenchOutcome.Rejected, null),
            AgentCliOutcomeMapper.Map(parsed, 4));
    }

    [Theory]
    [InlineData(0, true, null, AgentWorkbenchOutcome.Succeeded)]
    [InlineData(0, false, null, AgentWorkbenchOutcome.ExecutionFailure)]
    [InlineData(4, false, "input", AgentWorkbenchOutcome.MalformedInput)]
    [InlineData(3, false, "knowledge-unavailable", AgentWorkbenchOutcome.Rejected)]
    [InlineData(4, false, "tool-error", AgentWorkbenchOutcome.ExecutionFailure)]
    [InlineData(4, false, "serialization", AgentWorkbenchOutcome.ExecutionFailure)]
    [InlineData(4, false, "StaleRevision", AgentWorkbenchOutcome.ExecutionFailure)]
    [InlineData(2, false, null, AgentWorkbenchOutcome.ExecutionFailure)]
    public void Map_ToolReply_ReturnsExpectedOutcome(
        int exitCode, bool ok, string? errorCode, AgentWorkbenchOutcome outcome)
    {
        var parsed = Reply(AgentCliEnvelopeFamily.Tool, ok, errorCode);

        Assert.Equal(new AgentCliMappedOutcome(outcome, null), AgentCliOutcomeMapper.Map(parsed, exitCode));
    }

    [Fact]
    public void Map_ParseProblem_ReturnsExecutionFailureEvenOnExitZero()
    {
        var parsed = new AgentCliEnvelopeParseResult(null, AgentCliEnvelopeProblem.UsageResponse, null);

        Assert.Equal(new AgentCliMappedOutcome(AgentWorkbenchOutcome.ExecutionFailure, null),
            AgentCliOutcomeMapper.Map(parsed, 0));
    }

    [Theory]
    [InlineData("unresolved-cards", "UnresolvedCards")]
    [InlineData("invalid-deck", "InvalidDeck")]
    public void Map_DraftValidationReply_ReturnsTypedRejection(string wireCode, string mappedCode)
    {
        var parsed = Reply(AgentCliEnvelopeFamily.Tool, false, wireCode);

        var mapped = AgentCliOutcomeMapper.Map(parsed, 4);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, mapped.Outcome);
        Assert.Equal(mappedCode, mapped.ErrorCode?.ToString());
    }

    private static AgentCliEnvelopeParseResult Reply(AgentCliEnvelopeFamily family, bool ok, string? errorCode)
    {
        var envelope = new AgentCliEnvelope(
            family, 1, family == AgentCliEnvelopeFamily.Agent ? "status" : "draft-run-spec", ok,
            RunId: null, PreviewId: null, Data: null, Status: null, ErrorCode: errorCode, ErrorMessage: null,
            Warnings: []);

        return new AgentCliEnvelopeParseResult(envelope, AgentCliEnvelopeProblem.None, null);
    }
}
