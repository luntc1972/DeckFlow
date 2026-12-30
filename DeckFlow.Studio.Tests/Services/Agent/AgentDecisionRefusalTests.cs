using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises decision refusal projection through the real proposal adapter and run store.</summary>
public sealed class AgentDecisionRefusalTests
{
    private const string Rationale = "Keep the card.";
    private const string AlreadyReevaluated = "The agent evaluated this proposal again. Check the new result before you decide.";
    private const string CliStale = "The agent run changed before this request could be applied.";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Checks a stale acceptance when the coordinator already loaded the winning revision.</summary>
    [Fact]
    public Task Accept_CoordinatorNewerThanRenderedSnapshot_SetsRefusalAndStartsNoProcess() =>
        AssertRunMovedAsync(accept: true, loadCurrent: true);

    /// <summary>Checks a stale rejection when the coordinator already loaded the winning revision.</summary>
    [Fact]
    public Task Reject_CoordinatorNewerThanRenderedSnapshot_SetsRefusalAndStartsNoProcess() =>
        AssertRunMovedAsync(accept: false, loadCurrent: true);

    /// <summary>Labels the winning revision discovered during the decision reload.</summary>
    [Fact]
    public Task Accept_StoreChangedButCoordinatorDidNotSeeIt_SetsSameRefusal() =>
        AssertRunMovedAsync(accept: true, loadCurrent: false);

    /// <summary>Labels the supplied revision IDs when the service uses different wording.</summary>
    [Fact]
    public async Task AcceptAsync_StaleResultWithRevisionIdsAndOtherWording_ShowsRevisionLabels()
    {
        var service = new DecisionService();
        using var test = new DecisionFixture(decisionService: service);
        var shown = await test.LoadAsync();
        var current = test.ApplySibling();
        var baseRevision = test.Run.Initial.RevisionId;
        service.Result = AgentWorkbenchResult.StaleRevision(Guid.NewGuid(), current, baseRevision)
            with
        {
            Message = "This proposal is out of date."
        };
        test.QueueStatus();

        var result = await test.Accept(shown).WaitAsync(TestTimeout);

        test.AssertRefusal(result, AgentWorkbenchOutcome.Stale, MovedMessage(Label(current), Label(baseRevision)));
    }

    /// <summary>Keeps the service's stale message when it supplies no structured revision IDs.</summary>
    [Fact]
    public async Task AcceptAsync_StaleResultWithoutRevisionIds_KeepsMessage()
    {
        var service = new DecisionService();
        using var test = new DecisionFixture(decisionService: service);
        var shown = await test.LoadAsync();
        var current = test.ApplySibling();
        var baseRevision = test.Run.Initial.RevisionId;
        var message = MovedMessage(current.ToString("D"), baseRevision.ToString("D"));
        service.Result = AgentWorkbenchResult.Stale(Guid.NewGuid(), message);
        test.QueueStatus();

        var result = await test.Accept(shown).WaitAsync(TestTimeout);

        var refreshed = test.Snapshot();
        Assert.Equal(current.ToString("D"), refreshed.CurrentRevisionId);
        Assert.Equal(Label(current), refreshed.Run.CurrentRevisionLabel);
        test.AssertRefusal(result, AgentWorkbenchOutcome.Stale, message);
    }

    /// <summary>Projects the exact stale or already-decided reason after a CLI refusal.</summary>
    [Theory]
    [InlineData("moved")]
    [InlineData("accepted")]
    [InlineData("rejected")]
    public async Task Accept_StoreRefusesAfterGuardAllowed_SetsRefusalWithExactReason(string scenario)
    {
        using var test = new DecisionFixture();
        var shown = await test.LoadAsync();
        var reply = test.QueueDecision();
        var pending = test.Accept(shown);
        Assert.Equal(2, test.Runner.Invocations.Count);

        AgentErrorCode code;
        AgentWorkbenchOutcome outcome;
        string expected;
        if (scenario == "moved")
        {
            var current = test.ApplySibling();
            code = AgentErrorCode.StaleRevision;
            outcome = AgentWorkbenchOutcome.Stale;
            expected = MovedMessage(Label(current), Label(test.Run.Initial.RevisionId));
        }
        else
        {
            var state = scenario == "accepted" ? test.Run.Apply(test.Preview) : test.Run.Reject(test.Preview.Id, Rationale);
            var decision = Assert.Single(state.Decisions);
            code = AgentErrorCode.ProposalAlreadyDecided;
            outcome = AgentWorkbenchOutcome.Rejected;
            expected = $"This proposal was already {scenario} at {AgentRunClockText.FormatLocalTime(decision.RecordedAt, test.Clock.GetUtcNow(), test.Clock.LocalTimeZone)}.";
        }

        test.QueueStatus();
        reply.SetResult(test.Reply(code));
        var result = await pending.WaitAsync(TestTimeout);

        test.AssertRefusal(result, outcome, expected);
        Assert.Equal(3, test.Runner.Invocations.Count);
    }

    /// <summary>Preserves the distinct reasons for missing and reevaluated proposals.</summary>
    [Theory]
    [InlineData(true, "This proposal is no longer stored in the run.")]
    [InlineData(false, AlreadyReevaluated)]
    public async Task Accept_ProposalMissingOrEvaluatedAgain_KeepsItsOwnReason(bool missing, string expected)
    {
        using var test = new DecisionFixture(withGoal: true);
        var shown = await test.LoadAsync();
        if (missing)
        {
            var state = test.Run.State with { RevisionPreviews = new Dictionary<string, string>() };
            var payload = JsonSerializer.SerializeToElement(state, AgentRunStore.JsonOptions);
            var sha256 = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
            File.WriteAllBytes(Path.Combine(test.Run.RunDirectory, AgentRunStore.StateFileName),
                JsonSerializer.SerializeToUtf8Bytes(new { sha256, payload }));
        }
        else
        {
            test.Run.Evaluate(test.Preview, 40, 70);
        }

        test.QueueStatus();
        var result = await test.Accept(shown).WaitAsync(TestTimeout);

        test.AssertRefusal(result, AgentWorkbenchOutcome.Stale, expected);
        Assert.Equal(2, test.Runner.Invocations.Count);
    }

    /// <summary>Keeps the CLI sentence when the adapter cannot read the run after a refusal.</summary>
    [Fact]
    public async Task Accept_StoreRefusesAndRunIsUnreadable_KeepsCliSentence()
    {
        using var test = new DecisionFixture();
        var shown = await test.LoadAsync();
        var reply = test.QueueDecision();
        var pending = test.Accept(shown);
        test.QueueStatus();
        File.WriteAllText(Path.Combine(test.Run.RunDirectory, AgentRunStore.StateFileName), "invalid state");
        reply.SetResult(test.Reply(AgentErrorCode.StaleRevision));

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentErrorCode.StaleRevision, result.ErrorCode);
        test.AssertRefusal(result, AgentWorkbenchOutcome.Stale, CliStale);
    }

    /// <summary>Keeps an unknown revision identifier when the status reload fails.</summary>
    [Fact]
    public async Task Accept_RunMovedButReloadFails_KeepsTheUnknownIdentifier()
    {
        using var test = new DecisionFixture();
        var shown = await test.LoadAsync();
        var current = test.ApplySibling();
        test.Runner.Enqueue(CliResult(AgentCliCompletion.Exited, 4,
            StatusReply(test.Run.RunGuid, current, ok: false, error: """{"code":"RunLocked"}""")));

        var result = await test.Accept(shown).WaitAsync(TestTimeout);

        Assert.Equal(shown.CurrentRevisionId, test.Snapshot().CurrentRevisionId);
        test.AssertRefusal(result, AgentWorkbenchOutcome.Stale, MovedMessage(current.ToString(), Label(test.Run.Initial.RevisionId)));
    }

    /// <summary>Leaves unrelated CLI failures in the action result.</summary>
    [Fact]
    public async Task Accept_OtherFailure_SetsNoRefusal()
    {
        using var test = new DecisionFixture();
        var shown = await test.LoadAsync();
        test.Runner.Enqueue(test.Reply(AgentErrorCode.RunLocked));
        test.QueueStatus();

        var result = await test.Accept(shown).WaitAsync(TestTimeout);

        Assert.Equal(AgentErrorCode.RunLocked, result.ErrorCode);
        Assert.Equal("Another operation is using this agent run.", result.Message);
        Assert.Null(test.Snapshot().DecisionRefusal);
    }

    /// <summary>Preserves the refusal on direct loads and feed refreshes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refusal_RunIsLoadedAgain_IsKept(bool feed)
    {
        using var test = new DecisionFixture();
        var refusal = await test.RefuseAfterMoveAsync();

        if (feed)
        {
            var restored = test.Run.Rollback().CurrentRevisionId;
            Assert.True(await test.Coordinator.RefreshStoredProposalsAsync(test.Run.RunId, default).WaitAsync(TestTimeout));
            Assert.Equal(restored.ToString(), test.Snapshot().CurrentRevisionId);
        }
        else
        {
            await test.LoadAsync();
        }

        Assert.Equal(refusal, test.Snapshot().DecisionRefusal);
    }

    /// <summary>Clears only the selected run’s refusal.</summary>
    [Fact]
    public async Task ClearDecisionRefusal_SetRefusal_IsCleared()
    {
        using var test = new DecisionFixture();
        using var otherRun = new AgentRunReaderFixture(Deck(101, Card(First), Card(Second)), root: test.Run.Root, runId: Guid.NewGuid());
        var otherPreview = otherRun.Preview(removes: [Card(First)]);
        await test.RefuseAfterMoveAsync();
        var otherShown = await test.LoadAsync(otherRun);
        otherRun.Apply(otherRun.Preview(removes: [Card(Second)]));
        test.QueueStatus(otherRun);
        var otherResult = await test.Coordinator.AcceptAsync(otherShown, Proposal(otherShown, otherPreview.Id)).WaitAsync(TestTimeout);
        var otherBefore = test.Snapshot(otherRun);
        Assert.Equal(MovedMessage(Label(otherRun.State.CurrentRevisionId), Label(otherRun.Initial.RevisionId)), otherResult.Message);
        Assert.Equal(otherResult.Message, Assert.IsType<AgentDecisionRefusal>(otherBefore.DecisionRefusal).Message);

        var before = test.Snapshot();
        test.Coordinator.ClearDecisionRefusal(test.Run.RunId);

        Assert.Equal(before with { DecisionRefusal = null }, test.Snapshot());
        Assert.Same(otherBefore, test.Snapshot(otherRun));
    }

    /// <summary>Clears a refusal after a successful decision.</summary>
    [Fact]
    public async Task Refusal_LaterDecisionSucceeds_IsCleared()
    {
        using var test = new DecisionFixture(withGoal: true);
        var shown = await test.LoadAsync();
        var evaluated = test.Run.Evaluate(test.Preview, 40, 70);
        test.QueueStatus();
        var stale = await test.Accept(shown).WaitAsync(TestTimeout);
        test.AssertRefusal(stale, AgentWorkbenchOutcome.Stale, AlreadyReevaluated);

        var result = await test.AcceptAndApplyAsync(test.Snapshot(), evaluated);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Null(test.Snapshot().DecisionRefusal);
    }

    /// <summary>Loads the new header, deck, and decision once after acceptance.</summary>
    [Fact]
    public async Task Accept_Succeeded_LoadsRunOnce()
    {
        using var test = new DecisionFixture();
        var shown = await test.LoadAsync();
        var result = await test.AcceptAndApplyAsync(shown, test.Preview);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal("Accepted the proposal.", result.Message);
        Assert.Equal(new[] { "status", "apply", "status" },
            test.Runner.Invocations.Select(invocation => invocation.ExpectedCommand));
        var current = test.Run.State.CurrentRevisionId;
        var updated = test.Snapshot();
        Assert.Equal(current.ToString(), updated.CurrentRevisionId);
        Assert.Equal(Label(current), updated.Run.CurrentRevisionLabel);
        Assert.Equal(shown.Run.CardCount - 1, updated.Run.CardCount);
        Assert.Contains(shown.Deck, row => row.CardId == First);
        Assert.DoesNotContain(updated.Deck, row => row.CardId == First);
        Assert.Contains(updated.Deck, row => row.CardId == Second);
        var decision = Assert.IsType<AgentLastDecision>(updated.LastDecision);
        Assert.Equal(AgentProposalDecisionOutcome.Accepted, decision.Outcome);
        Assert.Equal(Label(current), decision.NewRevisionLabel);
    }

    /// <summary>Records a rejected answer as failed activity with its exact message.</summary>
    [Fact]
    public async Task Accept_ServiceRefuses_RecordsTheRefusalAsActivity()
    {
        using var test = new DecisionFixture();
        var shown = await test.LoadAsync();
        var reply = test.QueueDecision();
        var pending = test.Accept(shown);
        var decision = Assert.Single(test.Run.Reject(test.Preview.Id, Rationale).Decisions);
        test.QueueStatus();
        reply.SetResult(test.Reply(AgentErrorCode.ProposalAlreadyDecided));

        var result = await pending.WaitAsync(TestTimeout);

        var expected = $"This proposal was already rejected at {AgentRunClockText.FormatLocalTime(decision.RecordedAt, test.Clock.GetUtcNow(), test.Clock.LocalTimeZone)}.";
        test.AssertRefusal(result, AgentWorkbenchOutcome.Rejected, expected);
        var activity = Assert.Single(test.Snapshot().Activity);
        Assert.Equal("Failed", activity.State);
        Assert.Equal(expected, activity.Outcome);
    }

    [Fact]
    public async Task Accept_StoreRefusalWithOtherReason_KeepsCliSentenceAndSetsNoRefusal()
    {
        using var test = new DecisionFixture(withGoal: true);
        var shown = await test.LoadAsync();
        var reply = test.QueueDecision();
        var pending = test.Accept(shown);
        var stored = test.Run.Store.DecideRevisionPreview(test.Run.RunId, test.Preview.Id,
            assess: (_, _) => throw new AgentRunStore.StoreException(AgentErrorCode.DeadlineExpired));
        Assert.Equal(AgentErrorCode.DeadlineExpired, stored.Error);
        var decision = Assert.Single(test.Run.State.Decisions);
        Assert.Equal(AgentErrorCode.DeadlineExpired, decision.RefusalCode);
        Assert.Equal("Apply failed with DeadlineExpired.", decision.Rationale);
        var preview = Assert.IsType<AgentRevisionPreview>(test.Run.Store.ReadRevisionPreview(test.Run.RunId, test.Preview.Id).Value);
        Assert.NotEqual(preview.Evaluation.Reason, decision.Rationale);
        test.QueueStatus();
        reply.SetResult(test.Reply(AgentErrorCode.DeadlineExpired) with { ExitCode = 5 });

        var result = await pending.WaitAsync(TestTimeout);

        Assert.Equal(AgentErrorCode.DeadlineExpired, result.ErrorCode);
        Assert.Equal("The agent run reached its deadline.", result.Message);
        var snapshot = test.Snapshot();
        Assert.Null(snapshot.DecisionRefusal);
        var proposal = Proposal(snapshot, test.Preview.Id);
        Assert.Equal(AgentProposalDecisionOutcome.RefusedByStore, proposal.DecisionOutcome);
        Assert.Equal(stored.Diagnostic, proposal.DecisionReason);
    }

    /// <summary>Projects the stored evaluation reason and the store-refused proposal state.</summary>
    [Fact]
    public async Task Accept_StoreRecordsEvaluationRefusal_ShowsExactReasonAndStoredOutcome()
    {
        using var test = new DecisionFixture(withGoal: true);
        var shown = await test.LoadAsync();
        var reply = test.QueueDecision();
        var pending = test.Accept(shown);
        test.Run.Evaluate(test.Preview, baselineEvidence: null, candidateEvidence: null);
        var stored = test.Run.TryApply(test.Preview);
        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, stored.Error);
        Assert.False(string.IsNullOrWhiteSpace(stored.Diagnostic));
        test.QueueStatus();
        reply.SetResult(test.Reply(AgentErrorCode.RevisionEvidenceMissing));

        var result = await pending.WaitAsync(TestTimeout);

        test.AssertRefusal(result, AgentWorkbenchOutcome.Rejected, stored.Diagnostic!);
        var proposal = Proposal(test.Snapshot(), test.Preview.Id);
        Assert.Equal(AgentStoredProposalStatus.Rejected, proposal.Status);
        Assert.Equal(AgentProposalDecisionOutcome.RefusedByStore, proposal.DecisionOutcome);
        Assert.Equal(stored.Diagnostic, proposal.DecisionReason);
    }

    private static async Task AssertRunMovedAsync(bool accept, bool loadCurrent)
    {
        using var test = new DecisionFixture();
        var shown = await test.LoadAsync();
        var current = test.ApplySibling();
        if (loadCurrent)
        {
            Assert.Equal(current.ToString(), (await test.LoadAsync()).CurrentRevisionId);
        }

        var before = test.Runner.Invocations.Count;
        test.QueueStatus();
        var result = await (accept ? test.Accept(shown)
            : test.Coordinator.RejectAsync(shown, Proposal(shown, test.Preview.Id), Rationale)).WaitAsync(TestTimeout);

        test.AssertRefusal(result, AgentWorkbenchOutcome.Stale, MovedMessage(Label(current), Label(test.Run.Initial.RevisionId)));
        Assert.Equal(before + 1, test.Runner.Invocations.Count);
        Assert.All(test.Runner.Invocations, invocation => Assert.Equal("status", invocation.ExpectedCommand));
    }

    private static AgentWorkbenchProposal Proposal(AgentWorkbenchSnapshot snapshot, string id) =>
        Assert.Single(snapshot.Proposals, proposal => proposal.PreviewId == id);

    private static string Label(Guid id) => $"Revision {id.ToString("N")[..8]}";

    private static string MovedMessage(string current, string baseline) =>
        $"The run moved to {current}. This proposal was made against {baseline}.";

    private sealed class DecisionService : IAgentProposalService
    {
        internal AgentWorkbenchResult? Result { private get; set; }

        Task<AgentWorkbenchResult<AgentProposalPreview>> IAgentProposalService.PreviewAsync(AgentPreviewRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        Task<AgentWorkbenchResult> IAgentProposalService.ApplyAsync(Guid runId, AgentProposalViewToken view,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            Task.FromResult(Assert.IsType<AgentWorkbenchResult>(Result));

        Task<AgentWorkbenchResult> IAgentProposalService.RejectAsync(AgentRejectRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        Task<AgentWorkbenchResult<AgentEvaluationResult>> IAgentProposalService.RollbackAsync(AgentRollbackRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        Task<AgentWorkbenchResult<AgentDeckRevision>> IAgentProposalService.ImportAsync(AgentImportRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        Task<AgentWorkbenchResult<AgentAnalyzeResult>> IAgentProposalService.CompareAnalyzeAsync(Guid runId,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<AgentWorkbenchResult<AgentObservationResult>> IAgentProposalService.CompareRevisionsAsync(
            Guid runId, Guid revisionId, Guid againstRevisionId, AgentWorkbenchOperationContext context,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<AgentWorkbenchResult<AgentRunOutcome>> IAgentProposalService.FinishAsync(Guid runId,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class DecisionFixture : IDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly IServiceScope _scope;

        internal DecisionFixture(bool withGoal = false, DecisionService? decisionService = null)
        {
            IReadOnlyList<AgentGoal> goals = withGoal
                ? [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints, Direction = AgentGoalDirection.Increase }]
                : [];
            Run = new AgentRunReaderFixture(Deck(withGoal ? 102 : 101, Card(First), Card(Second)), goals: goals);
            Preview = withGoal
                ? Run.Evaluate(Run.Preview(removes: [Card(First), Card(Second)]), 40, 60)
                : Run.Preview(removes: [Card(First)]);
            var services = new ServiceCollection()
                .AddLogging()
                .AddStoreBackedAgentWorkbench(Run.Root)
                .AddSingleton<TimeProvider>(new FakeSuppressionTimeProvider(Run.Initial.CreatedAt))
                .AddSingleton<IAgentCliRunner>(Runner);
            if (decisionService is not null)
            {
                services.AddSingleton<IAgentProposalService>(decisionService);
            }

            _provider = services.BuildServiceProvider();
            _scope = _provider.CreateScope();
            Coordinator = _scope.ServiceProvider.GetRequiredService<AgentWorkbenchCoordinator>();
        }

        internal AgentRunReaderFixture Run { get; }
        internal AgentRevisionPreview Preview { get; }
        internal FakeAgentCliRunner Runner { get; } = new();
        internal AgentWorkbenchCoordinator Coordinator { get; }
        internal TimeProvider Clock => _scope.ServiceProvider.GetRequiredService<TimeProvider>();

        internal async Task<AgentWorkbenchSnapshot> LoadAsync(AgentRunReaderFixture? run = null)
        {
            run ??= Run;
            QueueStatus(run);
            return Assert.IsType<AgentWorkbenchSnapshot>(await Coordinator.LoadAsync(run.RunId).WaitAsync(TestTimeout));
        }

        internal AgentWorkbenchSnapshot Snapshot(AgentRunReaderFixture? run = null) =>
            Assert.IsType<AgentWorkbenchSnapshot>(Coordinator.GetSnapshot((run ?? Run).RunId));

        internal Task<AgentWorkbenchResult> Accept(AgentWorkbenchSnapshot shown) =>
            Coordinator.AcceptAsync(shown, Proposal(shown, Preview.Id));

        internal Guid ApplySibling() =>
            Run.Apply(Run.Preview(removes: [Card(Second)])).CurrentRevisionId;

        internal async Task<AgentDecisionRefusal> RefuseAfterMoveAsync()
        {
            var shown = await LoadAsync();
            var current = ApplySibling();
            QueueStatus();
            var result = await Accept(shown).WaitAsync(TestTimeout);
            return AssertRefusal(result, AgentWorkbenchOutcome.Stale, MovedMessage(Label(current), Label(Run.Initial.RevisionId)));
        }

        internal async Task<AgentWorkbenchResult> AcceptAndApplyAsync(AgentWorkbenchSnapshot shown, AgentRevisionPreview preview)
        {
            var reply = QueueDecision();
            var pending = Accept(shown);
            Assert.Equal("apply", Runner.Invocations[^1].ExpectedCommand);
            Run.Apply(preview);
            QueueStatus();
            reply.SetResult(Reply());
            return await pending.WaitAsync(TestTimeout);
        }

        internal AgentDecisionRefusal AssertRefusal(AgentWorkbenchResult result, AgentWorkbenchOutcome outcome, string message)
        {
            Assert.Equal(outcome, result.Outcome);
            Assert.Equal(message, result.Message);
            Assert.True(AgentPreviewId.TryParse(Preview.Id, out var previewId));
            var expected = new AgentDecisionRefusal(previewId, outcome, message);
            var refusal = Assert.IsType<AgentDecisionRefusal>(Snapshot().DecisionRefusal);
            Assert.Equal(expected, refusal);
            return refusal;
        }

        internal void QueueStatus(AgentRunReaderFixture? run = null)
        {
            run ??= Run;
            var response = JsonNode.Parse(StatusReply(run.RunGuid, run.State.CurrentRevisionId))!;
            // Use the stored revision deck instead of the canned status deck.
            response["data"]!["decklistRevisionId"] = Guid.Empty.ToString();
            response["data"]!["mode"] = run.State.RunSpec.Mode.ToString();
            response["status"]!["state"] = AgentWorkbenchRunState.Active.ToString();
            response["status"]!["deadline"] = run.State.RunSpec.Authorization.Budget.Deadline.ToString("O");
            Runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, response.ToJsonString()));
        }

        internal TaskCompletionSource<AgentCliRunResult> QueueDecision()
        {
            var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Runner.Enqueue(reply.Task);
            return reply;
        }

        internal AgentCliRunResult Reply(AgentErrorCode? error = null)
        {
            var json = JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                command = "apply",
                ok = error is null,
                runId = Run.RunGuid,
                previewId = error is null ? Preview.Id : null,
                error = error is { } code ? new { code = code.ToString() } : null
            });
            return CliResult(AgentCliCompletion.Exited, error is null ? 0 : 4, json);
        }

        public void Dispose()
        {
            _scope.Dispose();
            _provider.Dispose();
            Run.Dispose();
        }
    }
}
