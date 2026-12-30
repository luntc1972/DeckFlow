using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Tests;

public sealed class AgentWorkbenchResultTests
{
    /// <summary>Carries both revision IDs and the stale refusal sentence.</summary>
    [Fact]
    public void StaleRevision_TwoRevisions_CarriesIdsAndSentence()
    {
        var operationId = Guid.NewGuid();
        var current = Guid.NewGuid();
        var baseRevision = Guid.NewGuid();

        var result = AgentWorkbenchResult.StaleRevision(operationId, current, baseRevision);

        Assert.Equal(AgentWorkbenchOutcome.Stale, result.Outcome);
        Assert.Equal(AgentErrorCode.StaleRevision, result.ErrorCode);
        Assert.Equal(operationId, result.OperationId);
        var revisions = Assert.IsType<AgentStaleRevisions>(result.StaleRevisions);
        Assert.Equal(current, revisions.CurrentRevisionId);
        Assert.Equal(baseRevision, revisions.BaseRevisionId);
        Assert.Equal($"The run moved to {current:D}. This proposal was made against {baseRevision:D}.", result.Message);
    }

    [Fact]
    public void FactoriesClassifyAgentAndDraftToolResults()
    {
        var id = Guid.NewGuid();
        const string message = "User-safe message.";

        var results = new (AgentWorkbenchOutcome Outcome, AgentErrorCode? Code, AgentWorkbenchResult Result,
            AgentWorkbenchResult<string> TypedResult)[]
        {
            (AgentWorkbenchOutcome.Succeeded, null, AgentWorkbenchResult.Succeeded(id, message),
                AgentWorkbenchResult<string>.Succeeded(id, "value", message)),
            (AgentWorkbenchOutcome.MalformedInput, null, AgentWorkbenchResult.MalformedInput(id, message),
                AgentWorkbenchResult<string>.MalformedInput(id, message)),
            (AgentWorkbenchOutcome.Rejected, null, AgentWorkbenchResult.Rejected(id, message, null),
                AgentWorkbenchResult<string>.Rejected(id, message, null)),
            (AgentWorkbenchOutcome.Rejected, AgentErrorCode.RevisionRejected,
                AgentWorkbenchResult.Rejected(id, message, AgentErrorCode.RevisionRejected),
                AgentWorkbenchResult<string>.Rejected(id, message, AgentErrorCode.RevisionRejected)),
            (AgentWorkbenchOutcome.Exhausted, AgentErrorCode.BudgetExhausted,
                AgentWorkbenchResult.Exhausted(id, message, AgentErrorCode.BudgetExhausted),
                AgentWorkbenchResult<string>.Exhausted(id, message, AgentErrorCode.BudgetExhausted)),
            (AgentWorkbenchOutcome.Exhausted, AgentErrorCode.DeadlineExpired,
                AgentWorkbenchResult.Exhausted(id, message, AgentErrorCode.DeadlineExpired),
                AgentWorkbenchResult<string>.Exhausted(id, message, AgentErrorCode.DeadlineExpired)),
            (AgentWorkbenchOutcome.ExecutionFailure, null, AgentWorkbenchResult.ExecutionFailure(id, message),
                AgentWorkbenchResult<string>.ExecutionFailure(id, message)),
            (AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision, AgentWorkbenchResult.Stale(id, message),
                AgentWorkbenchResult<string>.Stale(id, message)),
            (AgentWorkbenchOutcome.Cancelled, AgentErrorCode.ObservationCancelled, AgentWorkbenchResult.Cancelled(id, message),
                AgentWorkbenchResult<string>.Cancelled(id, message)),
            (AgentWorkbenchOutcome.TimedOut, AgentErrorCode.ObservationTimedOut, AgentWorkbenchResult.TimedOut(id, message),
                AgentWorkbenchResult<string>.TimedOut(id, message)),
            (AgentWorkbenchOutcome.NotConnected, null, AgentWorkbenchResult.NotConnected(id, message),
                AgentWorkbenchResult<string>.NotConnected(id, message))
        };

        foreach (var (outcome, code, result, typed) in results)
        {
            Assert.Equal((outcome, code, id, message), (result.Outcome, result.ErrorCode, result.OperationId, result.Message));
            Assert.Equal((outcome, code, id, message), (typed.Outcome, typed.ErrorCode, typed.OperationId, typed.Message));
            Assert.Equal(outcome == AgentWorkbenchOutcome.Succeeded ? "value" : null, typed.Value);
        }
    }

    [Fact]
    public void FailureRetainsPostCallStatusAndSchemaVersion()
    {
        var status = new AgentRunStatusSummary
        {
            State = AgentWorkbenchRunState.Active,
            CurrentRevisionId = Guid.NewGuid(),
            Deadline = DateTimeOffset.UnixEpoch,
            Budget = new AgentBudgetSnapshot
            {
                Observations = new AgentBudgetCounterSnapshot(),
                Proposals = new AgentBudgetCounterSnapshot(),
                AcceptedRevisions = new AgentBudgetCounterSnapshot()
            }
        };

        var result = AgentWorkbenchResult<string>.Stale(Guid.NewGuid(), "The current revision changed.", status, schemaVersion: 1);
        Assert.Same(status, result.Status);
        Assert.Equal(1, result.SchemaVersion);
    }
}
