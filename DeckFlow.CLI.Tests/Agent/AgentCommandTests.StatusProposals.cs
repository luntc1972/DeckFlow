using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    [Fact]
    public async Task Status_NoProposal_ReturnsEmptyList()
    {
        using var run = new Fixture();
        await run.InitAsync();

        Assert.Empty((await ReadStatusProposalsAsync(run)).EnumerateArray());
    }

    [Fact]
    public async Task Status_PendingProposal_HasNoDecision()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        var stored = Assert.Single(run.Store.ReadProposals(run.State).Value!);

        var proposal = Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());

        Assert.Equal(previewId, Text(proposal, "previewId"));
        Assert.Equal(run.InitialId, proposal.GetProperty("baseRevisionId").GetGuid());
        Assert.Equal(stored.CandidateRevisionId, proposal.GetProperty("candidateRevisionId").GetGuid());
        Assert.Equal(nameof(AgentStoredProposalStatus.Pending), Text(proposal, "status"));
        Assert.Equal(JsonValueKind.Null, proposal.GetProperty("decision").ValueKind);
    }

    [Fact]
    public async Task Status_AppliedProposal_ReportsDecision()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");

        var proposal = Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());
        var decision = proposal.GetProperty("decision");

        Assert.Equal(previewId, Text(proposal, "previewId"));
        Assert.Equal(run.State.CurrentRevisionId, proposal.GetProperty("candidateRevisionId").GetGuid());
        Assert.Equal(nameof(AgentStoredProposalStatus.Applied), Text(proposal, "status"));
        Assert.Equal(nameof(AgentOperation.Apply), Text(decision, "operation"));
        Assert.Equal(Assert.Single(run.State.Decisions).RecordedAt, decision.GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, decision.GetProperty("refusalCode").ValueKind);
    }

    [Fact]
    public async Task Status_RejectedProposal_ReturnsOwnersReasonInFull()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        var reason = new string('r', 2048);
        AssertOk(await run.InvokeAsync("", "reject", run.RunId, previewId, reason), "reject");

        var proposal = Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());
        var decision = proposal.GetProperty("decision");
        var rationale = decision.GetProperty("rationale");

        Assert.Equal(nameof(AgentStoredProposalStatus.Rejected), Text(proposal, "status"));
        Assert.Equal(nameof(AgentOperation.Reject), Text(decision, "operation"));
        Assert.Equal(JsonValueKind.Null, decision.GetProperty("refusalCode").ValueKind);
        Assert.Equal("untrusted", Text(rationale, "label"));
        Assert.Equal(reason, Text(rationale, "text"));
        Assert.False(rationale.GetProperty("truncated").GetBoolean());
        Assert.Equal(2048, rationale.GetProperty("originalLength").GetInt32());
    }

    [Fact]
    public async Task Status_DecisionWithoutReason_HasNullRationale()
    {
        using var run = new Fixture();
        await run.InitAsync();
        await run.PreviewCutAsync();
        var candidate = Assert.Single(run.Store.ReadProposals(run.State).Value!).CandidateRevisionId;
        Require(run.Store.Reject(run.RunId, candidate));

        var proposal = Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());
        var decision = proposal.GetProperty("decision");

        Assert.Equal(nameof(AgentStoredProposalStatus.Rejected), Text(proposal, "status"));
        Assert.Equal(nameof(AgentOperation.Reject), Text(decision, "operation"));
        Assert.Equal(JsonValueKind.Null, decision.GetProperty("rationale").ValueKind);
    }

    [Fact]
    public async Task Status_RefusedApply_ReportsRefusalCode()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        run.Clock.Now = run.State.RunSpec.Authorization.Budget.Deadline;
        Assert.Equal(AgentErrorCode.DeadlineExpired, run.Workflow.Apply(run.RunId, previewId).Error);

        var proposal = Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());
        var decision = proposal.GetProperty("decision");

        Assert.Equal(nameof(AgentStoredProposalStatus.Rejected), Text(proposal, "status"));
        Assert.Equal(nameof(AgentOperation.Reject), Text(decision, "operation"));
        Assert.Equal(nameof(AgentErrorCode.DeadlineExpired), Text(decision, "refusalCode"));
    }

    [Fact]
    public async Task Status_SiblingAfterAccept_IsSuperseded()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var acceptedId = await run.PreviewCutAsync();
        var sibling = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Land)]), "preview", run.RunId),
            "preview");
        var siblingId = Text(sibling, "previewId");
        Assert.NotEqual(acceptedId, siblingId);
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, acceptedId), "apply");

        var proposals = (await ReadStatusProposalsAsync(run)).EnumerateArray()
            .ToDictionary(proposal => Text(proposal, "previewId"));

        Assert.Equal(2, proposals.Count);
        Assert.Equal(nameof(AgentStoredProposalStatus.Applied), Text(proposals[acceptedId], "status"));
        Assert.Equal(nameof(AgentStoredProposalStatus.Superseded), Text(proposals[siblingId], "status"));
        Assert.Equal(JsonValueKind.Null, proposals[siblingId].GetProperty("decision").ValueKind);
    }

    [Fact]
    public async Task Status_AfterDecision_UsesNoBudget()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");
        var before = run.State.GetChargedCost();

        Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());

        Assert.Equal(before, run.State.GetChargedCost());
    }

    [Fact]
    public async Task Status_BudgetExhausted_StillReportsDecision()
    {
        using var run = new Fixture(proposals: 1, acceptedRevisions: 1);
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");
        var state = run.State;
        var budget = state.RunSpec.Authorization.Budget;
        var used = state.GetChargedCost();
        Assert.Equal(budget.Limits.Proposals, used.Proposals);
        Assert.Equal(budget.Limits.AcceptedRevisions, used.AcceptedRevisions);
        Assert.True(run.Clock.Now < budget.Deadline);

        var envelope = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        var proposal = Assert.Single(envelope.GetProperty("data").GetProperty("proposals").EnumerateArray());

        Assert.Equal("BudgetExhausted", Text(envelope.GetProperty("status"), "state"));
        Assert.Equal(nameof(AgentOperation.Apply), Text(proposal.GetProperty("decision"), "operation"));
    }

    [Fact]
    public async Task Status_DeadlineExpired_StillReportsDecision()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "reject", run.RunId, previewId, "Keep the deck."), "reject");
        var state = run.State;
        var budget = state.RunSpec.Authorization.Budget;
        var used = state.GetChargedCost();
        Assert.True(used.Observations < budget.Limits.Observations);
        Assert.True(used.Proposals < budget.Limits.Proposals);
        Assert.True(used.AcceptedRevisions < budget.Limits.AcceptedRevisions);
        run.Clock.Now = budget.Deadline.AddSeconds(1);

        var envelope = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        var proposal = Assert.Single(envelope.GetProperty("data").GetProperty("proposals").EnumerateArray());

        Assert.Equal("DeadlineExpired", Text(envelope.GetProperty("status"), "state"));
        Assert.Equal(nameof(AgentOperation.Reject), Text(proposal.GetProperty("decision"), "operation"));
    }

    [Fact]
    public async Task Status_WithContext_HasSameProposals()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "reject", run.RunId, previewId, "Keep the deck."), "reject");

        var plain = await ReadStatusProposalsAsync(run);
        var withContext = await ReadStatusProposalsAsync(run, "--context");

        Assert.Single(plain.EnumerateArray());
        Assert.Equal(plain.GetRawText(), withContext.GetRawText());
    }

    [Fact]
    public async Task Status_ApplyAfterCapture_ReportsOneSnapshot()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        var captured = run.State;
        var applied = Require(run.Workflow.Apply(run.RunId, previewId));
        Assert.NotEqual(captured.CurrentRevisionId, applied.CurrentRevisionId);

        var data = JsonSerializer.SerializeToElement(ReadCapturedStatus(run, captured), AgentCommandJson.Output);
        var proposal = Assert.Single(data.GetProperty("proposals").EnumerateArray());

        Assert.Equal(captured.CurrentRevisionId, data.GetProperty("decklistRevisionId").GetGuid());
        Assert.Equal(captured.CurrentRevisionId, data.GetProperty("context").GetProperty("revisionId").GetGuid());
        Assert.Contains(data.GetProperty("decklist").EnumerateArray(), card => card.GetProperty("cardId").GetGuid() == Cut);
        Assert.Equal(previewId, Text(proposal, "previewId"));
        Assert.Equal(nameof(AgentStoredProposalStatus.Pending), Text(proposal, "status"));
        Assert.Equal(JsonValueKind.Null, proposal.GetProperty("decision").ValueKind);
    }

    [Fact]
    public async Task Status_DamagedPreview_ReportsStateCorrupt()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        var captured = run.State;
        var blobPath = Path.Combine(Path.GetDirectoryName(StatusStatePath(run))!, "blobs",
            captured.RevisionPreviews[previewId] + ".json");
        var bytes = File.ReadAllBytes(blobPath);
        bytes[0] ^= 1;
        File.WriteAllBytes(blobPath, bytes);

        Assert.Equal(AgentErrorCode.StateCorrupt, run.Store.ReadProposals(captured).Error);
        var error = Assert.Throws<AgentCommandException>(() => ReadCapturedStatus(run, captured));

        Assert.Equal(AgentErrorCode.StateCorrupt, error.Code);
    }

    [Fact]
    public async Task Status_LeavesCommittedFilesUnchanged()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var previewId = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "reject", run.RunId, previewId, "Keep the deck."), "reject");
        var statePath = StatusStatePath(run);
        var blobDirectory = Path.Combine(Path.GetDirectoryName(statePath)!, "blobs");
        var stateBytes = File.ReadAllBytes(statePath);
        var blobPaths = Directory.GetFiles(blobDirectory, "*.json").Order(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(blobPaths);
        var blobBytes = blobPaths.Select(File.ReadAllBytes).ToArray();

        Assert.Single((await ReadStatusProposalsAsync(run)).EnumerateArray());

        Assert.Equal(stateBytes, File.ReadAllBytes(statePath));
        Assert.Equal(blobPaths, Directory.GetFiles(blobDirectory, "*.json").Order(StringComparer.Ordinal).ToArray());
        for (var index = 0; index < blobPaths.Length; index++)
        {
            Assert.Equal(blobBytes[index], File.ReadAllBytes(blobPaths[index]));
        }
    }

    private static async Task<JsonElement> ReadStatusProposalsAsync(Fixture run, params string[] options)
    {
        var envelope = AssertOk(await run.InvokeAsync("", ["status", run.RunId, .. options]), "status");
        return envelope.GetProperty("data").GetProperty("proposals");
    }

    private static object ReadCapturedStatus(Fixture run, AgentRunState state)
    {
        var session = new AgentCommandSession(name => name == "MTG_DATA_DIR" ? run.Root : null, TextReader.Null,
            run.Clock, new Probe(), observationFactory: null, cardResolutionServices: null);
        return session.ReadStatusData(new AgentCommands.Request { RunId = run.RunId, State = state, IncludeContext = true });
    }

    private static string StatusStatePath(Fixture run) =>
        Assert.Single(Directory.GetFiles(run.Root, "state.json", SearchOption.AllDirectories));
}
