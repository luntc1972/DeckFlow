using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string SupervisedFlag = "DECKFLOW_AGENT_SUPERVISED";

    [Theory]
    [InlineData("apply")]
    [InlineData("reject")]
    [InlineData("rollback")]
    [InlineData("finish")]
    public async Task OwnerVerb_Supervised_RejectsWithoutChargeOrChange(string verb)
    {
        using var run = new Fixture();
        var args = await PrepareOwnerCommandAsync(run, verb);
        var before = run.State;
        run.EnvironmentOverrides[SupervisedFlag] = "1";

        AssertSupervisedRefusal(await run.InvokeAsync("", args), verb);

        var after = run.State;
        Assert.Equal(before.CurrentRevisionId, after.CurrentRevisionId);
        Assert.Equal(JsonSerializer.Serialize(before.Decisions), JsonSerializer.Serialize(after.Decisions));
        Assert.Equal(JsonSerializer.Serialize(before.Reservations), JsonSerializer.Serialize(after.Reservations));
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
    }

    [Theory]
    [InlineData("apply")]
    [InlineData("reject")]
    [InlineData("rollback")]
    [InlineData("finish")]
    public async Task OwnerVerb_Supervised_LeavesInterruptedStateAndCreatesNoLock(string verb)
    {
        using var run = new Fixture();
        var args = await PrepareOwnerCommandAsync(run, verb);
        var statePath = SupervisionStatePath(run);
        var interrupted = $"{statePath}.tmp-{Guid.NewGuid():D}";
        var lockPath = Path.Combine(Path.GetDirectoryName(statePath)!, "run.lock");
        File.Delete(lockPath);
        File.WriteAllText(interrupted, "interrupted state write");
        Assert.False(File.Exists(lockPath));
        run.EnvironmentOverrides[SupervisedFlag] = "1";

        AssertSupervisedRefusal(await run.InvokeAsync("", args), verb);

        Assert.True(File.Exists(interrupted));
        Assert.False(File.Exists(lockPath));
    }

    [Theory]
    [InlineData("apply", true)]
    [InlineData("apply", false)]
    [InlineData("reject", true)]
    [InlineData("reject", false)]
    public async Task Decision_SupervisedWithExpectedHash_RejectsWithoutChange(string verb, bool optionFirst)
    {
        using var run = new Fixture();
        var args = await PrepareOwnerCommandAsync(run, verb);
        var hash = run.State.RevisionPreviews[args[2]];
        var statePath = SupervisionStatePath(run);
        var before = File.ReadAllBytes(statePath);
        string[] command = optionFirst
            ? [verb, "--expected-preview-hash", hash, .. args[1..]]
            : [.. args[..3], "--expected-preview-hash", hash, .. args[3..]];
        run.EnvironmentOverrides[SupervisedFlag] = "1";

        AssertSupervisedRefusal(await run.InvokeAsync("", command), verb);

        Assert.Equal(before, File.ReadAllBytes(statePath));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    public async Task OwnerVerb_SupervisedFlagNotOne_Works(string? value)
    {
        using var run = new Fixture();
        var args = await PrepareOwnerCommandAsync(run, "apply");
        if (value is not null)
        {
            run.EnvironmentOverrides[SupervisedFlag] = value;
        }

        AssertOk(await run.InvokeAsync("", args), "apply");
        Assert.Equal(AgentOperation.Apply, Assert.Single(run.State.Decisions).Operation);
    }

    [Fact]
    public async Task Apply_SupervisedThenOwner_AppliesSameProposal()
    {
        using var run = new Fixture();
        var args = await PrepareOwnerCommandAsync(run, "apply");
        run.EnvironmentOverrides[SupervisedFlag] = "1";
        AssertSupervisedRefusal(await run.InvokeAsync("", args), "apply");

        run.EnvironmentOverrides.Remove(SupervisedFlag);

        AssertOk(await run.InvokeAsync("", args), "apply");
        Assert.NotEqual(run.InitialId, run.State.CurrentRevisionId);
        Assert.Equal(AgentOperation.Apply, Assert.Single(run.State.Decisions).Operation);
    }

    [Fact]
    public async Task Reject_SupervisedInvalidPreview_ReportsSupervision()
    {
        using var run = new Fixture();
        run.EnvironmentOverrides[SupervisedFlag] = "1";

        var result = await run.InvokeAsync("", "reject", "invalid-run", "invalid-preview", "Keep the current deck.");

        AssertSupervisedRefusal(result, "reject");
    }

    [Fact]
    public async Task Finish_SupervisedFinalizedRun_Rejects()
    {
        using var run = new Fixture(complete: true);
        await run.InitAsync();
        AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish");
        Assert.NotNull(run.State.Finalization);
        run.EnvironmentOverrides[SupervisedFlag] = "1";

        AssertSupervisedRefusal(await run.InvokeAsync("", "finish", run.RunId), "finish");
    }

    [Fact]
    public async Task Status_SupervisedAfterReject_ReturnsDecisionWithoutCharge()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        const string reason = "Keep the current deck.";
        AssertOk(await run.InvokeAsync("", "reject", run.RunId, previewId, reason), "reject");
        var chargedBefore = run.State.GetChargedCost();
        run.EnvironmentOverrides[SupervisedFlag] = "1";

        var proposal = Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());
        var decision = proposal.GetProperty("decision");
        var rationale = decision.GetProperty("rationale");

        Assert.Equal(previewId, Text(proposal, "previewId"));
        Assert.Equal(nameof(AgentStoredProposalStatus.Rejected), Text(proposal, "status"));
        Assert.Equal(nameof(AgentOperation.Reject), Text(decision, "operation"));
        Assert.Equal("untrusted", Text(rationale, "label"));
        Assert.Equal(reason, Text(rationale, "text"));
        Assert.Equal(chargedBefore, run.State.GetChargedCost());
    }

    [Fact]
    public async Task Preview_Supervised_StillWorks()
    {
        using var run = new Fixture();
        await run.InitAsync();
        run.EnvironmentOverrides[SupervisedFlag] = "1";

        var previewId = await run.PreviewCutAsync();

        Assert.True(run.State.RevisionPreviews.ContainsKey(previewId));
    }

    private static async Task<string[]> PrepareOwnerCommandAsync(Fixture run, string verb)
    {
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        if (verb is "rollback" or "finish")
        {
            AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");
        }

        return verb switch
        {
            "apply" => [verb, run.RunId, previewId],
            "reject" => [verb, run.RunId, previewId, "Keep the current deck."],
            "rollback" => [verb, run.RunId, run.State.CurrentRevisionId.ToString("D"), run.InitialId.ToString("D")],
            "finish" => [verb, run.RunId],
            _ => throw new ArgumentOutOfRangeException(nameof(verb), verb, null)
        };
    }

    private static string SupervisionStatePath(Fixture run) =>
        Path.Combine(run.Root, "agent-runs", run.RunId, AgentRunStore.StateFileName);

    private static void AssertSupervisedRefusal(CommandResult result, string verb)
    {
        AssertError(result, verb, nameof(AgentErrorCode.UserAuthorizationRequired), AgentCommandExitCodes.Rejected);
        Assert.Equal(JsonValueKind.Null, result.Json.GetProperty("runId").ValueKind);
        Assert.Equal(JsonValueKind.Null, result.Json.GetProperty("status").ValueKind);
        var message = Text(result.Json.GetProperty("error"), "message");
        Assert.Contains(verb, message);
        Assert.Contains("The owner decides in the Workbench or in a terminal of their own.", message);
        Assert.Contains("The agent must stop.", message);
    }
}
