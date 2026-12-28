using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string OutdatedPreviewHashMessage = "The agent evaluated this proposal again after it was shown.";
    private const string PreviewHashRejectReason = "Keep the current deck.";

    /// <summary>Returns the stale-evaluation error and leaves the state file untouched.</summary>
    [Theory]
    [InlineData("apply")]
    [InlineData("reject")]
    public async Task Decide_OutdatedExpectedHash_ReturnsStaleRevision(string command)
    {
        using var run = new Fixture(complete: true, goals:
        [
            new AgentGoal
            {
                Kind = AgentGoalKind.Castability,
                Unit = AgentGoalUnit.PercentagePoints,
                Direction = AgentGoalDirection.Increase
            }
        ]);
        await run.InitAsync();
        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, [Card(Land)], [Card(Cut)]),
            "preview", run.RunId), "preview");
        var previewId = Text(preview, "previewId");
        var candidate = preview.GetProperty("revisionId").GetGuid();
        var baselineEvidence = run.Evidence(run.InitialId, 40);
        var first = Require(run.Workflow.Evaluate(run.RunId, previewId, baselineEvidence, run.Evidence(candidate, 60)));
        var outdatedHash = run.State.RevisionPreviews[first.Id];
        var second = Require(run.Workflow.Evaluate(run.RunId, previewId, baselineEvidence, run.Evidence(candidate, 70)));
        Assert.Equal(first.Id, second.Id);
        Assert.NotEqual(outdatedHash, run.State.RevisionPreviews[second.Id]);

        var statePath = Path.Combine(run.Root, "agent-runs", run.RunId, AgentRunStore.StateFileName);
        var before = File.ReadAllBytes(statePath);
        var result = await InvokeDecisionWithHashAsync(run, command, previewId, outdatedHash);

        AssertError(result, command, nameof(AgentErrorCode.StaleRevision), AgentCommandExitCodes.Rejected);
        Assert.Equal(OutdatedPreviewHashMessage, Text(result.Json.GetProperty("error"), "message"));
        Assert.Equal(before, File.ReadAllBytes(statePath));
        Assert.Empty(run.State.Decisions);
    }

    /// <summary>Passes a matching hash through to the store for both decision commands.</summary>
    [Theory]
    [InlineData("apply", AgentOperation.Apply)]
    [InlineData("reject", AgentOperation.Reject)]
    public async Task Decide_MatchingExpectedHash_RecordsDecision(string command, AgentOperation operation)
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        var hash = run.State.RevisionPreviews[previewId];

        AssertOk(await InvokeDecisionWithHashAsync(run, command, previewId, hash), command);

        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(operation, decision.Operation);
        if (operation == AgentOperation.Reject)
        {
            Assert.Equal(PreviewHashRejectReason, decision.Rationale);
        }
    }

    /// <summary>Treats an explicitly supplied empty hash as a mismatch.</summary>
    [Theory]
    [InlineData("apply")]
    [InlineData("reject")]
    public async Task Decide_EmptyExpectedHash_ReturnsStaleRevision(string command)
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();

        var result = await InvokeDecisionWithHashAsync(run, command, previewId, "");

        AssertError(result, command, nameof(AgentErrorCode.StaleRevision), AgentCommandExitCodes.Rejected);
        Assert.Equal(OutdatedPreviewHashMessage, Text(result.Json.GetProperty("error"), "message"));
        Assert.Empty(run.State.Decisions);
    }

    /// <summary>Preserves an option-like rejection rationale after the argument separator.</summary>
    [Fact]
    public async Task Reject_ExpectedHashAndReasonAfterSeparator_KeepsReason()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        var hash = run.State.RevisionPreviews[previewId];
        const string reason = "--expected-preview-hash is part of my reason.";

        AssertOk(await run.InvokeAsync("", "reject", run.RunId, previewId, "--expected-preview-hash", hash, "--", reason), "reject");

        Assert.Equal(reason, Assert.Single(run.State.Decisions).Rationale);
    }

    /// <summary>Refuses an old hash after the same change set receives new judgments.</summary>
    [Theory]
    [InlineData("apply")]
    [InlineData("reject")]
    public async Task Decide_HashFromBeforeNewJudgments_ReturnsStaleRevision(string command)
    {
        using var run = PreviewHashJudgmentRun();
        await run.InitAsync();
        var (previewId, oldHash) = await PreviewWithNewJudgmentsAsync(run);
        var statePath = Path.Combine(run.Root, "agent-runs", run.RunId, AgentRunStore.StateFileName);
        var before = File.ReadAllBytes(statePath);

        var result = await InvokeDecisionWithHashAsync(run, command, previewId, oldHash);

        AssertError(result, command, nameof(AgentErrorCode.StaleRevision), AgentCommandExitCodes.Rejected);
        Assert.Equal(OutdatedPreviewHashMessage, Text(result.Json.GetProperty("error"), "message"));
        Assert.Equal(before, File.ReadAllBytes(statePath));
        Assert.Empty(run.State.Decisions);
    }

    /// <summary>Applies with the hash stored after the new favorable judgment.</summary>
    [Fact]
    public async Task Apply_HashAfterNewJudgments_Succeeds()
    {
        using var run = PreviewHashJudgmentRun();
        await run.InitAsync();
        var (previewId, _) = await PreviewWithNewJudgmentsAsync(run);
        var hash = run.State.RevisionPreviews[previewId];

        AssertOk(await InvokeDecisionWithHashAsync(run, "apply", previewId, hash), "apply");

        Assert.Equal(AgentOperation.Apply, Assert.Single(run.State.Decisions).Operation);
    }

    private static Fixture PreviewHashJudgmentRun() =>
        new(complete: true, goals: [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]);

    private static async Task<(string PreviewId, string FirstHash)> PreviewWithNewJudgmentsAsync(Fixture run)
    {
        var input = JsonNode.Parse(Change(run.InitialId, [Card(Land)], [Card(Cut)]))!.AsObject();
        var judgment = JsonNode.Parse("""
            {
                "goalIndex": 0,
                "baseline": { "assessment": "Unfavorable", "reason": "No engine outlets." },
                "candidate": { "assessment": "Unfavorable", "reason": "Still no engine outlets." }
            }
            """)!.AsObject();
        input["strategicAssessments"] = new JsonArray(judgment);
        var first = AssertOk(await run.InvokeAsync(input.ToJsonString(), "preview", run.RunId), "preview");
        var previewId = Text(first, "previewId");
        var firstHash = run.State.RevisionPreviews[previewId];

        judgment["candidate"]!["assessment"] = "Favorable";
        judgment["candidate"]!["reason"] = "Two engine outlets.";
        var second = AssertOk(await run.InvokeAsync(input.ToJsonString(), "preview", run.RunId), "preview");
        Assert.Equal(previewId, Text(second, "previewId"));
        var candidateId = second.GetProperty("revisionId").GetGuid();
        Assert.Equal(AgentQualitativeAssessment.Favorable, run.State.GoalJudgments[candidateId][0].Judgment.Assessment);
        return (previewId, firstHash);
    }

    private static Task<CommandResult> InvokeDecisionWithHashAsync(Fixture run, string command, string previewId, string hash) =>
        command == "apply"
            ? run.InvokeAsync("", command, run.RunId, previewId, "--expected-preview-hash", hash)
            : run.InvokeAsync("", command, run.RunId, previewId, "--expected-preview-hash", hash, PreviewHashRejectReason);
}
