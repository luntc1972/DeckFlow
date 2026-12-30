using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Logging;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises decision dispatch and result handling with a fake CLI runner and real stored proposals.</summary>
public sealed class AgentProposalServiceTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);
    private const string Rationale = "Keep the existing card.";

    /// <summary>Refuses stale, changed, or decided Apply requests before starting a CLI call.</summary>
    [Theory]
    [InlineData("stale", AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision)]
    [InlineData("changed", AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision)]
    [InlineData("applied", AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided)]
    [InlineData("rejected", AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided)]
    public Task Apply_GuardRefuses_StartsNoProcess(string scenario, AgentWorkbenchOutcome outcome, AgentErrorCode code) =>
        AssertGuardRefusalAsync(accept: true, scenario, outcome, code);

    /// <summary>Refuses stale, changed, or decided Reject requests before starting a CLI call.</summary>
    [Theory]
    [InlineData("stale", AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision)]
    [InlineData("changed", AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision)]
    [InlineData("applied", AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided)]
    [InlineData("rejected", AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided)]
    public Task Reject_GuardRefuses_StartsNoProcess(string scenario, AgentWorkbenchOutcome outcome, AgentErrorCode code) =>
        AssertGuardRefusalAsync(accept: false, scenario, outcome, code);

    /// <summary>A missing hash reaches the owner as a stale view before either builder runs.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Decision_NoHash_ReturnsStaleWithoutProcess(bool accept)
    {
        using var test = new DecisionFixture();
        var view = test.View with { PreviewBlobHash = null };

        var result = await test.Decide(accept, view).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Stale, result.Outcome);
        Assert.Equal(AgentErrorCode.StaleRevision, result.ErrorCode);
        Assert.Equal("The agent evaluated this proposal again. Check the new result before you decide.", result.Message);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        Assert.Empty(test.Runner.Invocations);
    }

    /// <summary>Returns success for a matching Apply reply.</summary>
    [Fact]
    public async Task Apply_Success_ReturnsSucceeded()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Reply("apply"));

        var result = await test.Decide(accept: true).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        var invocation = Assert.Single(test.Runner.Invocations);
        Assert.Equal(test.Context.OperationId, invocation.OperationId);
        Assert.Equal("apply", invocation.ExpectedCommand);
        Assert.Equal(test.View.PreviewBlobHash, invocation.Arguments[^1]);
    }

    /// <summary>Passes the owner's reason as one unchanged final argument.</summary>
    [Fact]
    public async Task Reject_Success_PassesReasonUnchanged()
    {
        using var test = new DecisionFixture();
        const string reason = " \n Keep this card. \n ";
        test.Runner.Enqueue(test.Reply("reject"));

        var result = await test.Decide(accept: false, reason: reason).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        var invocation = Assert.Single(test.Runner.Invocations);
        Assert.Equal(test.Context.OperationId, invocation.OperationId);
        Assert.Equal(reason, invocation.Arguments[^1]);
    }

    /// <summary>Rejects a success reply that identifies a different proposal.</summary>
    [Fact]
    public async Task Apply_ReplyForOtherPreview_IsExecutionFailure()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Reply("apply", previewId: new string('0', 64)));

        var result = await test.Decide(accept: true).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal("The CLI reply did not identify the requested proposal.", result.Message);
        Assert.Equal(result.Message, test.Journal.Find(test.Context.OperationId)?.Sentence);
        Assert.Single(test.Runner.Invocations);
    }

    [Fact]
    public async Task Apply_RunLockedReplyWithoutPreviewId_ReturnsRejectedWithCode()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Reply("apply", AgentErrorCode.RunLocked, withoutPreviewId: true));

        var result = await test.Decide(accept: true).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Equal(AgentErrorCode.RunLocked, result.ErrorCode);
        Assert.Equal("Another operation is using this agent run.", result.Message);
    }

    [Fact]
    public async Task Reject_RunLockedReplyWithoutPreviewId_ReturnsRejectedWithCode()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Reply("reject", AgentErrorCode.RunLocked, withoutPreviewId: true));

        var result = await test.Decide(accept: false).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Equal(AgentErrorCode.RunLocked, result.ErrorCode);
        Assert.Equal("Another operation is using this agent run.", result.Message);
    }

    [Fact]
    public async Task Apply_SuccessReplyWithoutPreviewId_IsExecutionFailure()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Reply("apply", withoutPreviewId: true));

        var result = await test.Decide(accept: true).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Null(result.ErrorCode);
        Assert.Equal("The CLI reply did not identify the requested proposal.", result.Message);
    }

    [Fact]
    public async Task Apply_FailureReplyForOtherPreview_IsExecutionFailure()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Reply("apply", AgentErrorCode.RunLocked, previewId: new string('0', 64)));

        var result = await test.Decide(accept: true).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Null(result.ErrorCode);
        Assert.Equal("The CLI reply did not identify the requested proposal.", result.Message);
    }

    [Fact]
    public async Task Reject_ProposalWithFailedGate_StartsTheProcess()
    {
        using var test = new DecisionFixture(constraints: new AgentConstraints { ProhibitedCards = [Second] });
        var refusal = await test.Decide(accept: true).WaitAsync(TestTimeout);
        Assert.Equal(AgentWorkbenchOutcome.Rejected, refusal.Outcome);
        Assert.Equal("The proposal evaluation has a failed gate.", refusal.Message);
        Assert.Empty(test.Runner.Invocations);

        test.Runner.Enqueue(test.Reply("reject"));

        var result = await test.Decide(accept: false).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal("reject", Assert.Single(test.Runner.Invocations).ExpectedCommand);
    }

    [Fact]
    public Task Apply_Failure_CarriesRunStatus() => AssertFailureCarriesRunStatusAsync("apply", accept: true);

    [Fact]
    public Task Reject_Failure_CarriesRunStatus() => AssertFailureCarriesRunStatusAsync("reject", accept: false);

    private static async Task AssertFailureCarriesRunStatusAsync(string command, bool accept)
    {
        using var test = new DecisionFixture();
        var revisionId = Guid.NewGuid();
        using var statusReply = JsonDocument.Parse(AgentRunServiceTests.StatusReply(test.Run.RunGuid, revisionId));
        test.Runner.Enqueue(test.Reply(command, AgentErrorCode.RunLocked, status: statusReply.RootElement.GetProperty("status")));

        var result = await test.Decide(accept).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Equal(AgentErrorCode.RunLocked, result.ErrorCode);
        var status = Assert.IsType<AgentRunStatusSummary>(result.Status);
        Assert.Equal(AgentWorkbenchRunState.Finalized, status.State);
        Assert.Equal(revisionId, status.CurrentRevisionId);
    }

    /// <summary>Uses the recorded acceptance time even when the original call still holds the slot.</summary>
    [Fact]
    public async Task Apply_StoreReportsAlreadyDecided_ReturnsRejectedWithCode()
    {
        using var test = new DecisionFixture();
        var reply = test.QueueReply();
        var pending = test.Decide(accept: true);
        Assert.Single(test.Runner.Invocations);
        using var reservation = test.InFlight.TryBegin(
            new(test.Context.OperationId, test.Run.RunGuid, "apply", test.Run.Initial.CreatedAt), out _);
        Assert.NotNull(reservation);
        var decision = Assert.Single(test.Run.Apply(test.Preview).Decisions);
        reply.SetResult(test.Reply("apply", AgentErrorCode.ProposalAlreadyDecided));

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Equal(AgentErrorCode.ProposalAlreadyDecided, result.ErrorCode);
        Assert.Equal($"This proposal was already accepted at {AgentRunClockText.FormatLocalTime(decision.RecordedAt, test.Clock.GetUtcNow(), test.Clock.LocalTimeZone)}.", result.Message);
        Assert.Single(test.Runner.Invocations);
    }

    /// <summary>Reports both revisions when a sibling wins the race to the store.</summary>
    [Fact]
    public async Task Apply_StoreReportsStale_ReturnsStale()
    {
        using var test = new DecisionFixture();
        var sibling = test.Run.Preview(removes: [Card(Second)]);
        var reply = test.QueueReply();
        var pending = test.Decide(accept: true);
        Assert.Single(test.Runner.Invocations);
        var current = test.Run.Apply(sibling).CurrentRevisionId;
        reply.SetResult(test.Reply("apply", AgentErrorCode.StaleRevision));

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Stale, result.Outcome);
        Assert.Equal(AgentErrorCode.StaleRevision, result.ErrorCode);
        Assert.Equal($"The run moved to {current}. This proposal was made against {test.Run.Initial.RevisionId}.", result.Message);
        Assert.Single(test.Runner.Invocations);
    }

    /// <summary>Sends the shown hash even if a new evaluation lands before the store decision.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Decision_EvaluatedAgainAfterGuardAllowed_ReturnsStale(bool accept)
    {
        using var test = new DecisionFixture(withGoal: true);
        var reply = test.QueueReply();
        var pending = test.Decide(accept);
        var invocation = Assert.Single(test.Runner.Invocations);
        var sentHash = invocation.Arguments[5];
        Assert.Equal(test.View.PreviewBlobHash, sentHash);
        var evaluated = test.Run.Evaluate(test.Preview, 40, 70);
        Assert.Equal(test.Preview.Id, evaluated.Id);
        Assert.NotEqual(sentHash, test.Run.State.RevisionPreviews[evaluated.Id]);
        var decision = accept
            ? test.Run.TryApply(evaluated, sentHash)
            : test.Run.TryReject(evaluated.Id, Rationale, sentHash);
        Assert.Equal(AgentErrorCode.StaleRevision, decision.Error);
        Assert.Empty(test.Run.State.Decisions);
        reply.SetResult(test.Reply(accept ? "apply" : "reject", AgentErrorCode.StaleRevision));

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Stale, result.Outcome);
        Assert.Equal(AgentErrorCode.StaleRevision, result.ErrorCode);
        Assert.Equal("The agent evaluated this proposal again. Check the new result before you decide.", result.Message);
        Assert.Single(test.Runner.Invocations);
    }

    /// <summary>Keeps the original CLI classification when the second guard read fails.</summary>
    [Fact]
    public async Task Apply_StoreReportsStaleButRunIsUnreadable_UsesCliSentence()
    {
        using var test = new DecisionFixture();
        var reply = test.QueueReply();
        var pending = test.Decide(accept: true);
        Assert.Single(test.Runner.Invocations);
        File.WriteAllText(Path.Combine(test.Run.RunDirectory, AgentRunStore.StateFileName), "invalid state");
        reply.SetResult(test.Reply("apply", AgentErrorCode.StaleRevision));

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Stale, result.Outcome);
        Assert.Equal(AgentErrorCode.StaleRevision, result.ErrorCode);
        Assert.Equal("The agent run changed before this request could be applied.", result.Message);
        Assert.Single(test.Runner.Invocations);
    }

    /// <summary>Reports a pending decision without retrying or recording a failure.</summary>
    [Fact]
    public async Task Apply_StillRunning_ReportsItAndDoesNotRetry()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Completion(AgentCliCompletion.StillRunning));

        var result = await test.Decide(accept: true).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.TimedOut, result.Outcome);
        Assert.Null(result.ErrorCode);
        Assert.Equal("The decision is still running. This page shows the result as soon as it is stored.", result.Message);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        Assert.Equal(test.Context.OperationId, Assert.Single(test.Runner.Invocations).OperationId);
        Assert.Null(test.Journal.Find(test.Context.OperationId));
        Assert.Empty(test.Log.Entries);
    }

    /// <summary>Reports a competing decision admitted after the guard without recording a failure.</summary>
    [Fact]
    public async Task Reject_AlreadyRunning_ReportsOtherDecision()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Completion(AgentCliCompletion.AlreadyRunning));

        var result = await test.Decide(accept: false).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Null(result.ErrorCode);
        Assert.Equal("Another decision for this run is still running.", result.Message);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        Assert.Equal(test.Context.OperationId, Assert.Single(test.Runner.Invocations).OperationId);
        Assert.Null(test.Journal.Find(test.Context.OperationId));
        Assert.Empty(test.Log.Entries);
    }

    /// <summary>Keeps the CLI result when cancellation follows the start of the mutation.</summary>
    [Fact]
    public async Task Apply_CancelledAfterStart_ReturnsCliResult()
    {
        using var test = new DecisionFixture();
        using var cancellation = new CancellationTokenSource();
        var reply = test.QueueReply();
        var pending = test.Decide(accept: true, cancellationToken: cancellation.Token);
        Assert.Single(test.Runner.Invocations);
        cancellation.Cancel();
        reply.SetResult(test.Reply("apply"));

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        Assert.Single(test.Runner.Invocations);
    }

    [Fact]
    public async Task Apply_RunnerThrows_ReturnsExecutionFailureWithFixedSentence()
    {
        using var test = new DecisionFixture();
        var exception = new InvalidOperationException("Apply runner failed after start.");
        var reply = test.QueueReply();
        var pending = test.Decide(accept: true);
        Assert.Single(test.Runner.Invocations);
        reply.SetException(exception);

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal("Studio could not confirm the result. Load the run again to see whether the decision was stored.", result.Message);
        Assert.Null(result.ErrorCode);
        Assert.DoesNotContain(exception.Message, result.Message);
    }

    [Fact]
    public async Task Reject_RunnerThrows_ReturnsExecutionFailureWithFixedSentence()
    {
        using var test = new DecisionFixture();
        var exception = new InvalidOperationException("Reject runner failed after start.");
        var reply = test.QueueReply();
        var pending = test.Decide(accept: false, reason: Rationale);
        Assert.Single(test.Runner.Invocations);
        reply.SetException(exception);

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal("Studio could not confirm the result. Load the run again to see whether the decision was stored.", result.Message);
        Assert.Null(result.ErrorCode);
        Assert.DoesNotContain(exception.Message, result.Message);
        Assert.DoesNotContain(Rationale, JsonSerializer.Serialize(test.Journal.Find(test.Context.OperationId)));
        Assert.All(test.Log.Entries, entry =>
        {
            Assert.DoesNotContain(Rationale, entry.Message);
            Assert.DoesNotContain(Rationale, entry.Exception?.ToString() ?? string.Empty);
        });
    }

    /// <summary>Logs the apply command, run ID, and exception type without exposing the exception.</summary>
    [Fact]
    public async Task ApplyAsync_RunnerThrows_LogsRunCommandAndExceptionTypeWithoutException()
    {
        using var test = new DecisionFixture();
        const string marker = "Private apply runner failure details";
        test.Runner.Enqueue(Task.FromException<AgentCliRunResult>(new IOException(marker)));

        var result = await test.Decide(accept: true).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal(AgentProposalService.UnconfirmedDecisionMessage, result.Message);
        var warning = Assert.Single(test.Log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(test.Run.RunGuid.ToString(), warning.Message);
        Assert.Contains("Proposal apply", warning.Message);
        Assert.Contains(nameof(IOException), warning.Message);
        Assert.Null(warning.Exception);
        Assert.DoesNotContain(marker, warning.Message);
    }

    /// <summary>Logs the reject command when the runner throws.</summary>
    [Fact]
    public async Task RejectAsync_RunnerThrows_LogsRejectCommand()
    {
        using var test = new DecisionFixture();
        const string marker = "Private reject runner failure details";
        test.Runner.Enqueue(Task.FromException<AgentCliRunResult>(new IOException(marker)));

        var result = await test.Decide(accept: false, reason: Rationale).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal(AgentProposalService.UnconfirmedDecisionMessage, result.Message);
        var warning = Assert.Single(test.Log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(test.Run.RunGuid.ToString(), warning.Message);
        Assert.Contains("Proposal reject", warning.Message);
        Assert.Contains(nameof(IOException), warning.Message);
        Assert.Null(warning.Exception);
        Assert.DoesNotContain(marker, warning.Message);
    }

    /// <summary>Propagates runner cancellation with an uncancelled caller token without logging a warning.</summary>
    [Fact]
    public async Task ApplyAsync_RunnerThrowsOperationCanceled_IsCancellationNotUnconfirmed()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(Task.FromException<AgentCliRunResult>(new OperationCanceledException()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            test.Decide(accept: true, cancellationToken: CancellationToken.None).WaitAsync(TestTimeout));

        Assert.DoesNotContain(test.Log.Entries, entry => entry.Level == LogLevel.Warning);
    }

    /// <summary>Propagates runner cancellation during rejection without logging a warning.</summary>
    [Fact]
    public async Task RejectAsync_RunnerThrowsOperationCanceled_IsCancellationNotUnconfirmed()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(Task.FromException<AgentCliRunResult>(new OperationCanceledException()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            test.Decide(accept: false, cancellationToken: CancellationToken.None).WaitAsync(TestTimeout));

        Assert.DoesNotContain(test.Log.Entries, entry => entry.Level == LogLevel.Warning);
    }

    /// <summary>Refuses a non-owner apply decision without invoking the CLI.</summary>
    [Fact]
    public async Task ApplyAsync_NonOwnerCaller_ReturnsMalformedInputAndStartsNoProcess()
    {
        using var test = new DecisionFixture();
        var context = test.Context with { Caller = AgentWorkbenchCaller.Model };
        test.Runner.Enqueue(test.Reply("apply"));

        var result = await test.Service.ApplyAsync(test.Run.RunGuid, test.View, context).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Proposal decisions require the owner caller.", result.Message);
        Assert.Equal(context.OperationId, result.OperationId);
        Assert.Empty(test.Runner.Invocations);
    }

    /// <summary>Refuses a non-owner apply decision before checking the stale view.</summary>
    [Fact]
    public async Task ApplyAsync_NonOwnerCallerWithStaleView_ReturnsMalformedInput()
    {
        using var test = new DecisionFixture();
        var context = test.Context with { Caller = AgentWorkbenchCaller.Model };
        var view = test.View with { PreviewBlobHash = null };

        var result = await test.Service.ApplyAsync(test.Run.RunGuid, view, context).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Proposal decisions require the owner caller.", result.Message);
        Assert.Equal(context.OperationId, result.OperationId);
        Assert.Empty(test.Runner.Invocations);
    }

    /// <summary>Refuses a non-owner reject decision without invoking the CLI.</summary>
    [Fact]
    public async Task RejectAsync_NonOwnerCaller_ReturnsMalformedInputAndStartsNoProcess()
    {
        using var test = new DecisionFixture();
        var context = test.Context with { Caller = AgentWorkbenchCaller.Model };
        var request = new AgentRejectRequest { RunId = test.Run.RunGuid, View = test.View, Rationale = Rationale };
        test.Runner.Enqueue(test.Reply("reject"));

        var result = await test.Service.RejectAsync(request, context).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Proposal decisions require the owner caller.", result.Message);
        Assert.Equal(context.OperationId, result.OperationId);
        Assert.Empty(test.Runner.Invocations);
    }

    /// <summary>Refuses blank and oversized rationale without invoking the CLI.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reject_BlankOrTooLongReason_IsMalformedInput(bool tooLong)
    {
        using var test = new DecisionFixture();
        var reason = tooLong ? new string('a', 2049) : " \n ";

        var result = await test.Decide(accept: false, reason: reason).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Reject rationale must be between 1 and 2048 characters and contain non-whitespace text.", result.Message);
        Assert.Empty(test.Runner.Invocations);
    }

    /// <summary>Refuses a reason that the child process would truncate at a NUL.</summary>
    [Fact]
    public Task Reject_NulInReason_IsMalformedInput() => AssertInvalidRationaleAsync("Keep\0the card.");

    /// <summary>Refuses an unpaired UTF-16 surrogate before it can be replaced in transit.</summary>
    [Fact]
    public Task Reject_UnpairedSurrogateInReason_IsMalformedInput() => AssertInvalidRationaleAsync("Keep \uD800 the card.");

    /// <summary>Persists and logs only the sanitized failure details, even when the CLI echoes the reason.</summary>
    [Fact]
    public async Task Reject_Failure_JournalAndLogHaveNoReasonText()
    {
        using var test = new DecisionFixture();
        test.Runner.Enqueue(test.Reply("reject", AgentErrorCode.ProposalAlreadyDecided, ownerText: Rationale));

        var result = await test.Decide(accept: false).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Equal("This proposal already has a decision.", result.Message);
        var failure = Assert.IsType<AgentCliFailure>(test.Journal.Find(test.Context.OperationId));
        Assert.Equal("This proposal already has a decision.", failure.Sentence);
        Assert.Equal("ProposalAlreadyDecided", failure.CliErrorCode);
        Assert.Equal(test.Context.OperationId, failure.CorrelationId);
        Assert.Equal(new AgentCliFailureDetail[]
        {
            new("Command", "reject"),
            new("Completion", "Exited"),
            new("Exit code", "4"),
            new("Schema version", "1"),
            new("Error code", "ProposalAlreadyDecided"),
            new("Message", ""),
            new("Warnings", "")
        }, failure.Details.ToArray());
        Assert.Empty(failure.UnresolvedCards);
        var log = Assert.Single(test.Log.Entries);
        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.Null(log.Exception);
        Assert.Equal($"Agent CLI call {test.Context.OperationId} reject failed: completion Exited, exit 4, code ProposalAlreadyDecided, "
            + $"arguments agent reject {test.Run.RunGuid:D} {test.Preview.Id} --expected-preview-hash {test.View.PreviewBlobHash} -- <redacted>, stderr <redacted>",
            log.Message);
        Assert.Single(test.Runner.Invocations);
    }

    /// <summary>Preserves the disconnected service's response for each delegated operation.</summary>
    [Theory]
    [InlineData("preview")]
    [InlineData("rollback")]
    [InlineData("import")]
    [InlineData("compare-analyze")]
    [InlineData("compare-revisions")]
    [InlineData("finish")]
    public async Task OtherOperations_ReturnNotConnected(string operation)
    {
        using var test = new DecisionFixture();
        var id = test.Run.RunGuid;
        var revision = test.Run.Initial.RevisionId;
        var context = test.Context;
        var service = test.Service;
        var result = operation switch
        {
            "preview" => Fields(await service.PreviewAsync(new()
            {
                RunId = id,
                ChangeSet = new() { BaseRevisionId = revision }
            }, context).WaitAsync(TestTimeout)),
            "rollback" => Fields(await service.RollbackAsync(new()
            {
                RunId = id,
                ExpectedCurrentRevisionId = revision,
                TargetRevisionId = revision
            }, context).WaitAsync(TestTimeout)),
            "import" => Fields(await service.ImportAsync(new() { RunId = id, Commanders = [], Cards = [] }, context).WaitAsync(TestTimeout)),
            "compare-analyze" => Fields(await service.CompareAnalyzeAsync(id).WaitAsync(TestTimeout)),
            "compare-revisions" => Fields(await service.CompareRevisionsAsync(id, revision, revision, context).WaitAsync(TestTimeout)),
            "finish" => Fields(await service.FinishAsync(id, context).WaitAsync(TestTimeout)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        Assert.Equal((AgentWorkbenchOutcome.NotConnected, AgentWorkbenchMessages.NotConnected,
            operation == "compare-analyze" ? Guid.Empty : context.OperationId), result);
        Assert.Empty(test.Runner.Invocations);
    }

    private static (AgentWorkbenchOutcome, string, Guid) Fields<T>(AgentWorkbenchResult<T> result) =>
        (result.Outcome, result.Message, result.OperationId);

    private static async Task AssertGuardRefusalAsync(bool accept, string scenario, AgentWorkbenchOutcome outcome, AgentErrorCode code)
    {
        using var test = new DecisionFixture();
        var view = test.View;
        switch (scenario)
        {
            case "stale":
                test.Run.Apply(test.Run.Preview(removes: [Card(Second)]));
                break;
            case "changed":
                view = view with { PreviewBlobHash = new string('0', 64) };
                break;
            case "applied":
                test.Run.Apply(test.Preview);
                break;
            case "rejected":
                test.Run.Reject(test.Preview.Id, Rationale);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        var result = await test.Decide(accept, view).WaitAsync(TestTimeout);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        Assert.Empty(test.Runner.Invocations);
        Assert.Null(test.Journal.Find(test.Context.OperationId));
    }

    private static async Task AssertInvalidRationaleAsync(string reason)
    {
        using var test = new DecisionFixture();

        var result = await test.Decide(accept: false, reason: reason).WaitAsync(TestTimeout);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Reject rationale contains an invalid character.", result.Message);
        Assert.Equal(test.Context.OperationId, result.OperationId);
        Assert.Empty(test.Runner.Invocations);
        Assert.Null(test.Journal.Find(test.Context.OperationId));
        Assert.Empty(test.Log.Entries);
    }

    private sealed class MutationRunner(FakeAgentCliRunner runner) : IAgentCliRunner
    {
        public Task<AgentCliRunResult> RunAsync(AgentCliInvocation invocation, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return runner.RunAsync(invocation, CancellationToken.None);
        }
    }

    private sealed class DecisionFixture : IDisposable
    {
        private readonly CapturingLoggerProvider _provider = new();
        private readonly ILoggerFactory _loggerFactory;

        internal DecisionFixture(bool withGoal = false, AgentConstraints? constraints = null)
        {
            IReadOnlyList<AgentGoal> goals = withGoal
                ? [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints, Direction = AgentGoalDirection.Increase }]
                : [];
            Run = new AgentRunReaderFixture(Deck(withGoal ? 102 : 101, Card(First), Card(Second)), constraints: constraints, goals: goals);
            Preview = withGoal
                ? Run.Evaluate(Run.Preview(removes: [Card(First), Card(Second)]), 40, 60)
                : Run.Preview(removes: [Card(First)]);
            Assert.True(AgentPreviewId.TryParse(Preview.Id, out var previewId));
            View = new(previewId, Run.State.RevisionPreviews[Preview.Id], Run.Initial.RevisionId);
            var host = new FakeAgentHostEnvironment();
            host.Variables[IAgentHostEnvironment.RunRootVariable] = Run.Root;
            _loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(_provider));
            var recorder = new AgentCliFailureRecorder(host, new AgentCliFailureLog(_loggerFactory.CreateLogger<AgentCliFailureLog>()), Journal);
            Clock = new FakeSuppressionTimeProvider(Run.Initial.CreatedAt);
            var guard = new AgentProposalDecisionGuard(AgentProposalDecisionGuardTests.CreateReader(Run), InFlight, Clock);
            Service = new(guard, new MutationRunner(Runner), recorder, _loggerFactory.CreateLogger<AgentProposalService>());
        }

        internal AgentRunReaderFixture Run { get; }
        internal AgentRevisionPreview Preview { get; }
        internal AgentProposalViewToken View { get; }
        internal AgentProposalService Service { get; }
        internal TimeProvider Clock { get; }
        internal AgentWorkbenchOperationContext Context { get; } = new() { OperationId = Guid.NewGuid(), Caller = AgentWorkbenchCaller.Owner };
        internal FakeAgentCliRunner Runner { get; } = new();
        internal AgentCliInFlightRegistry InFlight { get; } = new();
        internal AgentCliFailureJournal Journal { get; } = new();
        internal CapturingLogger Log => _provider.Logger;

        internal Task<AgentWorkbenchResult> Decide(bool accept, AgentProposalViewToken? view = null,
            string reason = Rationale, CancellationToken cancellationToken = default) =>
            accept ? Service.ApplyAsync(Run.RunGuid, view ?? View, Context, cancellationToken)
                : Service.RejectAsync(new() { RunId = Run.RunGuid, View = view ?? View, Rationale = reason }, Context, cancellationToken);

        internal TaskCompletionSource<AgentCliRunResult> QueueReply()
        {
            var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Runner.Enqueue(reply.Task);
            return reply;
        }

        internal AgentCliRunResult Completion(AgentCliCompletion completion) =>
            new(Context.OperationId, completion, null, [], false, "", TimeSpan.Zero, "deckflow", null, null);

        internal AgentCliRunResult Reply(string command, AgentErrorCode? error = null, string? previewId = null,
            string? ownerText = null, bool withoutPreviewId = false, JsonElement? status = null)
        {
            var stdout = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1,
                command,
                ok = error is null,
                runId = Run.RunGuid,
                previewId = withoutPreviewId ? null : previewId ?? Preview.Id,
                status,
                error = error is { } code ? new { code = code.ToString(), message = ownerText } : null,
                warnings = ownerText is null ? Array.Empty<string>() : new[] { ownerText }
            });
            return new(Context.OperationId, AgentCliCompletion.Exited, error is null ? 0 : 4, stdout, false,
                ownerText ?? "", TimeSpan.Zero, "deckflow", null, null);
        }

        public void Dispose()
        {
            _loggerFactory.Dispose();
            Run.Dispose();
        }
    }
}
