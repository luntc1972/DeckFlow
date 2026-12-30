using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises decisions against the real read-only projection of a run.</summary>
public sealed class AgentProposalDecisionGuardTests
{
    private readonly Guid _operationId = Guid.NewGuid();
    private readonly AgentCliInFlightRegistry _inFlight = new();

    /// <summary>Refuses when the state cannot be read.</summary>
    [Fact]
    public void Check_UnreadableRun_Refuses()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));
        File.WriteAllText(Path.Combine(run.RunDirectory, AgentRunStore.StateFileName), "invalid state");

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.ExecutionFailure, null,
            "Studio cannot read the run. Nothing was sent.");
    }

    /// <summary>Gives finalization precedence over proposal status.</summary>
    [Fact]
    public void Check_FinishedRun_Refuses()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)));
        var view = View(run, run.Preview(removes: [Card(First)]));
        run.Finish();

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Rejected, AgentErrorCode.RunFinalized,
            "This run is already finished.");
    }

    [Fact]
    public void Check_FinishedRunWithOtherDecisionRunning_RefusesAsFinished()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)));
        var view = View(run, run.Preview(removes: [Card(First)]));
        run.Finish();
        using var reservation = _inFlight.TryBegin(new(Guid.NewGuid(), run.RunGuid, "reject", run.Initial.CreatedAt), out _);
        Assert.NotNull(reservation);

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Rejected, AgentErrorCode.RunFinalized,
            "This run is already finished.");
    }

    [Fact]
    public void Check_OtherCommandRunning_Allows()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));
        using var reservation = _inFlight.TryBegin(new(Guid.NewGuid(), run.RunGuid, "status", run.Initial.CreatedAt), out _);
        Assert.NotNull(reservation);

        Assert.Null(Check(run, view));
    }

    /// <summary>Recognizes either verb as an in-flight decision.</summary>
    [Theory]
    [InlineData("apply")]
    [InlineData("reject")]
    public void Check_OtherDecisionRunning_Refuses(string command)
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));
        using var reservation = _inFlight.TryBegin(new(Guid.NewGuid(), run.RunGuid, command, run.Initial.CreatedAt), out _);
        Assert.NotNull(reservation);

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Rejected, null,
            "Another decision for this run is still running.");
    }

    /// <summary>Refuses a proposal ID that is absent from the capture.</summary>
    [Fact]
    public void Check_MissingProposal_Refuses()
    {
        using var run = NewRun();
        Assert.True(AgentPreviewId.TryParse(new string('a', 64), out var id));
        var view = new AgentProposalViewToken(id, new string('b', 64), run.Initial.RevisionId);

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision,
            "This proposal is no longer stored in the run.");
    }

    /// <summary>Reports the original acceptance time even after the head advances.</summary>
    [Fact]
    public void Check_AppliedProposal_Refuses()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        var view = View(run, preview);
        var decision = Assert.Single(run.Apply(preview).Decisions);

        var clock = new FakeSuppressionTimeProvider(run.Initial.CreatedAt);
        AssertRefusal(Check(run, view, clock: clock), AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided,
            $"This proposal was already accepted at {AgentRunClockText.FormatLocalTime(decision.RecordedAt, clock.GetUtcNow(), clock.LocalTimeZone)}.");
    }

    /// <summary>Reports the original rejection time.</summary>
    [Fact]
    public void Check_RejectedProposal_Refuses()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        var view = View(run, preview);
        var decision = Assert.Single(run.Reject(preview.Id, "Keep this card.").Decisions);

        var clock = new FakeSuppressionTimeProvider(run.Initial.CreatedAt);
        AssertRefusal(Check(run, view, clock: clock), AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided,
            $"This proposal was already rejected at {AgentRunClockText.FormatLocalTime(decision.RecordedAt, clock.GetUtcNow(), clock.LocalTimeZone)}.");
    }

    /// <summary>Reports the acceptance time in the guard clock's local time zone.</summary>
    [Fact]
    public void Check_AlreadyDecided_ShowsLocalTime()
    {
        var now = new DateTimeOffset(2026, 12, 12, 12, 5, 0, TimeSpan.Zero);
        using var run = new AgentRunReaderFixture(Deck(102, Card(First), Card(Second)), startTime: now);
        var clock = new ManualAgentTimeProvider
        {
            Zone = TimeZoneInfo.CreateCustomTimeZone("UTC+02:00", TimeSpan.FromHours(2), "UTC+02:00", "UTC+02:00")
        };
        clock.Advance(now - DateTimeOffset.UnixEpoch);
        var preview = run.Preview(removes: [Card(First)]);
        var view = View(run, preview);
        run.Apply(preview);

        AssertRefusal(Check(run, view, clock: clock), AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided,
            "This proposal was already accepted at 14:05.");
    }

    /// <summary>Includes the local date when the decision was recorded before today.</summary>
    [Fact]
    public void Check_DecidedOnAnEarlierDay_ShowsTheDate()
    {
        var recordedAt = new DateTimeOffset(2026, 12, 12, 12, 5, 0, TimeSpan.Zero);
        using var run = new AgentRunReaderFixture(Deck(102, Card(First), Card(Second)), startTime: recordedAt);
        var clock = new ManualAgentTimeProvider
        {
            Zone = TimeZoneInfo.CreateCustomTimeZone("UTC+02:00", TimeSpan.FromHours(2), "UTC+02:00", "UTC+02:00")
        };
        clock.Advance(recordedAt.AddDays(1) - DateTimeOffset.UnixEpoch);
        var preview = run.Preview(removes: [Card(First)]);
        var view = View(run, preview);
        var decision = Assert.Single(run.Apply(preview).Decisions);

        var refusal = Check(run, view, clock: clock);

        AssertRefusal(refusal, AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided,
            "This proposal was already accepted at 12 Dec 14:05.");
        Assert.NotEqual(
            $"This proposal was already accepted at {AgentRunClockText.FormatLocalTime(decision.RecordedAt, decision.RecordedAt, clock.LocalTimeZone)}.",
            refusal?.Message);
    }

    /// <summary>Reports the captured head and the proposal's base when the token is stale.</summary>
    [Fact]
    public void Check_RunMovedOn_RefusesWithBothRevisions()
    {
        using var run = NewRun();
        var oldRevision = run.Initial.RevisionId;
        var current = run.Apply(run.Preview(removes: [Card(Second)])).CurrentRevisionId;
        var preview = run.Preview(removes: [Card(Land)]);
        var view = View(run, preview) with { CurrentRevisionId = oldRevision };

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision,
            $"The run moved to {current}. This proposal was made against {current}.");
    }

    [Fact]
    public void Check_RunMovedOnAndOtherHash_RefusesAsMovedOn()
    {
        using var run = NewRun();
        var oldRevision = run.Initial.RevisionId;
        var current = run.Apply(run.Preview(removes: [Card(Second)])).CurrentRevisionId;
        var preview = run.Preview(removes: [Card(Land)]);
        var view = View(run, preview) with { CurrentRevisionId = oldRevision, PreviewBlobHash = new string('0', 64) };

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision,
            $"The run moved to {current}. This proposal was made against {current}.");
    }

    [Fact]
    public void Check_HashDiffersOnlyInCase_RefusesAsStale()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));
        var upperHash = view.PreviewBlobHash!.ToUpperInvariant();
        Assert.NotEqual(view.PreviewBlobHash, upperHash);

        AssertRefusal(Check(run, view with { PreviewBlobHash = upperHash }), AgentWorkbenchOutcome.Stale,
            AgentErrorCode.StaleRevision, "The agent evaluated this proposal again. Check the new result before you decide.");
    }

    /// <summary>Refuses a superseded proposal even when the token names the current head.</summary>
    [Fact]
    public void Check_SupersededProposal_RefusesWithBothRevisions()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        var view = View(run, preview);
        var current = run.Apply(run.Preview(removes: [Card(Second)])).CurrentRevisionId;

        var result = Check(run, view with { CurrentRevisionId = current });

        AssertRefusal(result, AgentWorkbenchOutcome.Stale,
            AgentErrorCode.StaleRevision, $"The run moved to {current}. This proposal was made against {run.Initial.RevisionId}.");
        var revisions = Assert.IsType<AgentStaleRevisions>(result?.StaleRevisions);
        Assert.Equal(current, revisions.CurrentRevisionId);
        Assert.Equal(run.Initial.RevisionId, revisions.BaseRevisionId);
    }

    /// <summary>Refuses a token for different preview content under the same ID.</summary>
    [Fact]
    public void Check_OtherHash_Refuses()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)])) with { PreviewBlobHash = new string('0', 64) };

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision,
            "The agent evaluated this proposal again. Check the new result before you decide.");
    }

    /// <summary>Refuses a token without a content hash.</summary>
    [Fact]
    public void Check_NoHash_Refuses()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)])) with { PreviewBlobHash = null };

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Stale, AgentErrorCode.StaleRevision,
            "The agent evaluated this proposal again. Check the new result before you decide.");
    }

    /// <summary>Refuses to accept a proposal with a failed gate.</summary>
    [Fact]
    public void Check_AcceptWithFailedGate_Refuses()
    {
        using var run = NewRun(constraints: new AgentConstraints { ProhibitedCards = [First] });
        var view = View(run, run.Preview(removes: [Card(Land)]));

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Rejected, null,
            "The proposal evaluation has a failed gate.");
    }

    /// <summary>Uses the CLI sentence at the sealed deadline.</summary>
    [Fact]
    public void Check_AcceptAfterDeadline_Refuses()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));
        var clock = new FakeSuppressionTimeProvider(run.State.RunSpec.Authorization.Budget.Deadline.AddSeconds(1));

        AssertRefusal(Check(run, view, clock: clock), AgentWorkbenchOutcome.Exhausted, AgentErrorCode.DeadlineExpired,
            "The agent run reached its deadline.");
    }

    /// <summary>Refuses if the accepted-revision budget is spent, even after rollback.</summary>
    [Fact]
    public void Check_AcceptWithoutBudget_Refuses()
    {
        using var run = new AgentRunReaderFixture(Deck(107, Card(First)));
        var limit = run.State.RunSpec.Authorization.Budget.Limits.AcceptedRevisions;
        for (var accepted = 0; accepted < limit - 1; accepted++)
        {
            run.Apply(run.Preview(removes: [Card(Land)]));
        }

        var view = View(run, run.Preview(removes: [Card(First)]));
        run.Apply(run.Preview(removes: [Card(Land)]));
        run.Rollback();

        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.Exhausted, AgentErrorCode.BudgetExhausted,
            "The agent run has used its budget.");
    }

    /// <summary>Allows an eligible proposal that still matches the token.</summary>
    [Fact]
    public void Check_PendingProposal_Allows()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));

        Assert.Null(Check(run, view));
    }

    /// <summary>Acceptance policy does not block a rejection.</summary>
    [Fact]
    public void Check_RejectOfProposalWithFailedGate_Allows()
    {
        using var run = NewRun(constraints: new AgentConstraints { ProhibitedCards = [First] });
        var view = View(run, run.Preview(removes: [Card(Land)]));

        Assert.Null(Check(run, view, accept: false));
    }

    /// <summary>Decides from the captured state when a sibling is applied during projection.</summary>
    [Fact]
    public void Check_RunChangesDuringRead_JudgesOneCapture()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));
        var sibling = run.Preview(removes: [Card(Second)]);
        var paths = run.State.RevisionPreviews.Values
            .Select(hash => AgentRunStore.BlobPath(run.RunDirectory, hash)).ToHashSet(StringComparer.Ordinal);
        var changed = false;
        var clock = new FakeSuppressionTimeProvider(run.Initial.CreatedAt);
        var reader = new AgentRunStoreReader(run.Root, new LocalVolumeProbe(), clock, path =>
        {
            if (!changed && paths.Contains(path))
            {
                changed = true;
                run.Apply(sibling);
            }

            return AgentRunStore.ReadSharedBytes(path);
        }, retryCount: 0);
        var guard = new AgentProposalDecisionGuard(reader, _inFlight, clock);

        Assert.Null(guard.Check(run.RunGuid, view, _operationId, accept: true));
        Assert.True(changed);
        Assert.Equal(sibling.Candidate.Revision.RevisionId, run.State.CurrentRevisionId);
    }

    [Fact]
    public void Check_MissingEvaluationData_RefusesAsIncompleteEvaluation()
    {
        using var run = NewRun();
        var preview = run.Preview(removes: [Card(First)]);
        var view = View(run, preview);
        var incomplete = preview with { Evaluation = preview.Evaluation with { Gates = null! } };
        var blob = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(incomplete, AgentRunStore.JsonOptions));
        var hash = AgentHash.Sha256(blob);
        File.WriteAllBytes(AgentRunStore.BlobPath(run.RunDirectory, hash), blob);
        RewriteStatePayload(run, payload =>
        {
            payload["blobHashes"]!.AsArray().Add(hash);
            payload["revisionPreviews"]![preview.Id] = hash;
        });

        AssertRefusal(Check(run, view with { PreviewBlobHash = hash }), AgentWorkbenchOutcome.Rejected, null,
            "The proposal evaluation is incomplete.");
    }

    [Fact]
    public void Check_MissingReservationData_RefusesAsUnreadableRun()
    {
        using var run = NewRun();
        var view = View(run, run.Preview(removes: [Card(First)]));
        RewriteStatePayload(run, payload => payload["reservations"]![0]!["cost"] = null);

        Assert.Equal(AgentRunReadStatus.Ok, CreateReader(run).ReadRunWithProposals(run.RunGuid, out _).Status);
        AssertRefusal(Check(run, view), AgentWorkbenchOutcome.ExecutionFailure, null,
            "Studio cannot read the run. Nothing was sent.");
    }

    private static void RewriteStatePayload(AgentRunReaderFixture run, Action<JsonNode> rewrite)
    {
        var path = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
        var envelope = JsonNode.Parse(File.ReadAllBytes(path))!;
        var payload = envelope["payload"]!;
        rewrite(payload);
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
        File.WriteAllText(path, envelope.ToJsonString());
    }

    private static AgentRunReaderFixture NewRun(AgentConstraints? constraints = null) =>
        new(Deck(102, Card(First), Card(Second)), constraints: constraints);

    private AgentWorkbenchResult? Check(AgentRunReaderFixture run, AgentProposalViewToken view, bool accept = true,
        TimeProvider? clock = null) =>
        new AgentProposalDecisionGuard(CreateReader(run), _inFlight, clock ?? new FakeSuppressionTimeProvider(run.Initial.CreatedAt))
            .Check(run.RunGuid, view, _operationId, accept);

    private void AssertRefusal(AgentWorkbenchResult? result, AgentWorkbenchOutcome outcome, AgentErrorCode? code, string message)
    {
        Assert.NotNull(result);
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(message, result.Message);
        Assert.Equal(_operationId, result.OperationId);
    }

    private static AgentProposalViewToken View(AgentRunReaderFixture run, AgentRevisionPreview preview)
    {
        Assert.True(AgentPreviewId.TryParse(preview.Id, out var id));
        var state = run.State;
        return new(id, state.RevisionPreviews[preview.Id], state.CurrentRevisionId);
    }

    internal static AgentRunStoreReader CreateReader(AgentRunReaderFixture run) =>
        new(run.Root, new LocalVolumeProbe(), new FakeSuppressionTimeProvider(run.Initial.CreatedAt), retryCount: 0);

    private sealed class LocalVolumeProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }
}
