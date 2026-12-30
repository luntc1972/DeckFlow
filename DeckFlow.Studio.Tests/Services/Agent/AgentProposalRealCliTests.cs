using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises proposal decisions through Studio and the built CLI.</summary>
public sealed class AgentProposalRealCliTests
{
    private const int RejectedExitCode = 4;
    private const string Rationale = "  Keep the original card for the next revision.  ";
    private readonly string _cliPath = AgentRealCli.FindCli();

    /// <summary>Exercises the supervised and owner decision paths on the same stored run.</summary>
    [RealCliFact]
    public async Task RoundTrip_SameRun_RefusesAgentAcceptsOwnerAndReportsDecision()
    {
        using var run = CreateRun();
        var first = run.Preview(removes: [Card(First)]);
        var sibling = run.Preview(removes: [Card(Second)]);
        var firstView = View(run, first);
        var siblingView = View(run, sibling);
        var before = ReadStateBytes(run);
        var supervised = await AgentRealCli.RunAsync(_cliPath, run.Root, true, "apply", run.RunId, first.Id);
        AssertRejected(supervised, AgentErrorCode.UserAuthorizationRequired);
        Assert.Equal(before, ReadStateBytes(run));

        await using var starter = new CountingAgentCliProcessStarter();
        await using var provider = AgentRealCli.BuildProvider(_cliPath, run.Root, starter);
        await AcceptAsync(provider, run, firstView);
        Assert.Equal(first.Candidate.Revision.RevisionId, run.State.CurrentRevisionId);
        var shownHash = Assert.IsType<string>(firstView.PreviewBlobHash);
        Assert.Equal(new[] { "agent", "apply", run.RunId, first.Id, "--expected-preview-hash", shownHash },
            Assert.Single(starter.Arguments));

        await AssertStaleWithoutStartAsync(provider, starter, run, siblingView);

        var proposals = await ReadProposalsAsync(run, supervised: true);
        Assert.Equal("Apply", Decision(proposals, first.Id, "Applied").GetProperty("operation").GetString());
        AssertSuperseded(proposals, sibling.Id);
    }

    /// <summary>Verifies the current revision and the absence of a decision for the sibling.</summary>
    [RealCliFact]
    public async Task Accept_ShownProposal_MovesRunAndSupersedesSibling()
    {
        using var run = CreateRun();
        var first = run.Preview(removes: [Card(First)]);
        var sibling = run.Preview(removes: [Card(Second)]);
        await using var starter = new CountingAgentCliProcessStarter();
        await using var provider = AgentRealCli.BuildProvider(_cliPath, run.Root, starter);

        await AcceptAsync(provider, run, View(run, first));

        Assert.Equal(first.Candidate.Revision.RevisionId, run.State.CurrentRevisionId);
        AssertSuperseded(await ReadProposalsAsync(run), sibling.Id);
    }

    /// <summary>Checks that two successive feed reads report the accepted revision's decision once.</summary>
    [RealCliFact]
    public async Task Accept_ShownProposal_FeedReportsDecisionOnce()
    {
        using var run = CreateRun();
        var preview = run.Preview(removes: [Card(First)]);
        await using var starter = new CountingAgentCliProcessStarter();
        await using var provider = AgentRealCli.BuildProvider(_cliPath, run.Root, starter);
        var producer = provider.GetRequiredService<AgentRunFeedProducer>();
        var feed = provider.GetRequiredService<IAgentRunFeed>();
        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        var head = feed.Read(run.RunGuid, null);
        var cursor = new AgentRunFeedCursor { Epoch = head.Epoch, Sequence = head.LatestSequence };

        await AcceptAsync(provider, run, View(run, preview));

        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        var first = feed.Read(run.RunGuid, cursor);
        Assert.Equal(AgentRunReadStatus.Ok, producer.Check(run.RunGuid).Status);
        var second = feed.Read(run.RunGuid, cursor with { Epoch = first.Epoch, Sequence = first.LatestSequence });
        Assert.Single(first.Events.Concat(second.Events),
            entry => entry.Kind == AgentRunFeedEventKind.DecisionRecorded &&
                entry.RevisionId == preview.Candidate.Revision.RevisionId);
        Assert.Equal("Apply", Decision(await ReadProposalsAsync(run), preview.Id, "Applied")
            .GetProperty("operation").GetString());
    }

    /// <summary>Checks that the stale-view guard refuses a sibling before a process starts.</summary>
    [RealCliFact]
    public async Task Accept_StaleSibling_StartsNoProcess()
    {
        using var run = CreateRun();
        var first = run.Preview(removes: [Card(First)]);
        var sibling = run.Preview(removes: [Card(Second)]);
        var siblingView = View(run, sibling);
        await using var starter = new CountingAgentCliProcessStarter();
        await using var provider = AgentRealCli.BuildProvider(_cliPath, run.Root, starter);

        await AcceptAsync(provider, run, View(run, first));

        await AssertStaleWithoutStartAsync(provider, starter, run, siblingView);
    }

    /// <summary>Reads the owner's rejection rationale back through the CLI.</summary>
    [RealCliFact]
    public async Task Reject_WithReason_IsReadBackThroughStatus()
    {
        using var run = CreateRun();
        var preview = run.Preview(removes: [Card(First)]);
        await using var starter = new CountingAgentCliProcessStarter();
        await using var provider = AgentRealCli.BuildProvider(_cliPath, run.Root, starter);

        await RejectAsync(provider, run, View(run, preview));

        AssertRejectDecision(await ReadProposalsAsync(run), preview.Id);
    }

    /// <summary>Checks the CLI's store-level refusal for a previously decided proposal.</summary>
    [RealCliFact]
    public async Task Apply_AlreadyDecidedInStore_ReturnsRejectedWithCode()
    {
        using var run = CreateRun();
        var preview = run.Preview(removes: [Card(First)]);
        await using var starter = new CountingAgentCliProcessStarter();
        await using var provider = AgentRealCli.BuildProvider(_cliPath, run.Root, starter);
        await AcceptAsync(provider, run, View(run, preview));

        var result = await AgentRealCli.RunAsync(_cliPath, run.Root, false, "apply", run.RunId, preview.Id);

        AssertRejected(result, AgentErrorCode.ProposalAlreadyDecided);
    }

    /// <summary>Checks both CLI decision commands against an outdated preview hash.</summary>
    [RealCliFact]
    public async Task Decide_OutdatedExpectedHash_RefusesAndChangesNothing()
    {
        using var run = CreateRun();
        var preview = run.Preview(removes: [Card(First)]);
        var hash = run.State.RevisionPreviews[preview.Id];
        var outdatedHash = (hash[0] == '0' ? "1" : "0") + hash[1..];
        var before = ReadStateBytes(run);
        string[][] commands =
        [
            ["apply", run.RunId, preview.Id, "--expected-preview-hash", outdatedHash],
            ["reject", run.RunId, preview.Id, "--expected-preview-hash", outdatedHash, Rationale]
        ];

        foreach (var command in commands)
        {
            var result = await AgentRealCli.RunAsync(_cliPath, run.Root, false, command);
            AssertRejected(result, AgentErrorCode.StaleRevision);
            Assert.Equal(before, ReadStateBytes(run));
            Assert.Equal(JsonValueKind.Null, Decision(await ReadProposalsAsync(run), preview.Id, "Pending").ValueKind);
        }
    }

    /// <summary>Checks that each owner verb leaves the state file untouched when used under supervision.</summary>
    [RealCliFact]
    public async Task OwnerVerbs_SupervisedProcess_AreRefusedAndChangeNothing()
    {
        using var run = CreateRun();
        var current = run.Apply(run.Preview(removes: [Card(First)]));
        var preview = run.Preview(removes: [Card(Second)]);
        var before = ReadStateBytes(run);
        string[][] commands =
        [
            ["apply", run.RunId, preview.Id],
            ["reject", run.RunId, preview.Id, Rationale],
            ["rollback", run.RunId, current.CurrentRevisionId.ToString("D"), run.Initial.RevisionId.ToString("D")],
            ["finish", run.RunId]
        ];

        foreach (var command in commands)
        {
            var result = await AgentRealCli.RunAsync(_cliPath, run.Root, true, command);
            AssertRejected(result, AgentErrorCode.UserAuthorizationRequired);
            Assert.Equal(before, ReadStateBytes(run));
        }
    }

    /// <summary>Checks that supervision permits reading an owner's rejection decision.</summary>
    [RealCliFact]
    public async Task Status_SupervisedProcess_ReturnsOwnerDecision()
    {
        using var run = CreateRun();
        var preview = run.Preview(removes: [Card(First)]);
        await using var starter = new CountingAgentCliProcessStarter();
        await using var provider = AgentRealCli.BuildProvider(_cliPath, run.Root, starter);

        await RejectAsync(provider, run, View(run, preview));

        AssertRejectDecision(await ReadProposalsAsync(run, supervised: true), preview.Id);
    }

    private static AgentRunReaderFixture CreateRun() =>
        new(Deck(102, Card(First), Card(Second)), startTime: DateTimeOffset.UtcNow, storeCardFacts: true);

    private static AgentProposalViewToken View(AgentRunReaderFixture run, AgentRevisionPreview preview)
    {
        Assert.True(AgentPreviewId.TryParse(preview.Id, out var id));
        var state = run.State;
        return new(id, state.RevisionPreviews[preview.Id], state.CurrentRevisionId);
    }

    private static AgentWorkbenchOperationContext Owner() =>
        new() { OperationId = Guid.NewGuid(), Caller = AgentWorkbenchCaller.Owner };

    private static async Task AcceptAsync(ServiceProvider provider, AgentRunReaderFixture run, AgentProposalViewToken view)
    {
        using var timeout = new CancellationTokenSource(AgentRealCli.ProcessTimeout);
        var result = await provider.GetRequiredService<IAgentProposalService>()
            .ApplyAsync(run.RunGuid, view, Owner(), timeout.Token).WaitAsync(AgentRealCli.ProcessTimeout);
        Assert.True(result.Outcome == AgentWorkbenchOutcome.Succeeded, result.Message);
    }

    private static async Task RejectAsync(ServiceProvider provider, AgentRunReaderFixture run, AgentProposalViewToken view)
    {
        var request = new AgentRejectRequest { RunId = run.RunGuid, View = view, Rationale = Rationale };
        using var timeout = new CancellationTokenSource(AgentRealCli.ProcessTimeout);
        var result = await provider.GetRequiredService<IAgentProposalService>()
            .RejectAsync(request, Owner(), timeout.Token).WaitAsync(AgentRealCli.ProcessTimeout);
        Assert.True(result.Outcome == AgentWorkbenchOutcome.Succeeded, result.Message);
    }

    private static async Task AssertStaleWithoutStartAsync(ServiceProvider provider, CountingAgentCliProcessStarter starter,
        AgentRunReaderFixture run, AgentProposalViewToken view)
    {
        var proposals = provider.GetRequiredService<IAgentProposalService>();
        var owner = Owner();
        using var timeout = new CancellationTokenSource(AgentRealCli.ProcessTimeout);
        var before = starter.Count;
        var result = await proposals.ApplyAsync(run.RunGuid, view, owner, timeout.Token).WaitAsync(AgentRealCli.ProcessTimeout);
        var after = starter.Count;
        Assert.Equal(before, after);
        Assert.Equal(AgentWorkbenchOutcome.Stale, result.Outcome);
        Assert.Equal(AgentErrorCode.StaleRevision, result.ErrorCode);
    }

    private static byte[] ReadStateBytes(AgentRunReaderFixture run) =>
        File.ReadAllBytes(Path.Combine(run.RunDirectory, AgentRunStore.StateFileName));

    private async Task<JsonElement> ReadProposalsAsync(AgentRunReaderFixture run, bool supervised = false)
    {
        var result = await AgentRealCli.RunAsync(_cliPath, run.Root, supervised, "status", run.RunId);
        Assert.True(result.ExitCode == 0, result.Envelope.GetRawText());
        return result.Envelope.GetProperty("data").GetProperty("proposals");
    }

    private static JsonElement Decision(JsonElement proposals, string previewId, string status)
    {
        var proposal = Assert.Single(proposals.EnumerateArray(),
            entry => entry.GetProperty("previewId").GetString() == previewId);
        Assert.Equal(status, proposal.GetProperty("status").GetString());
        return proposal.GetProperty("decision");
    }

    private static void AssertSuperseded(JsonElement proposals, string previewId) =>
        Assert.Equal(JsonValueKind.Null, Decision(proposals, previewId, "Superseded").ValueKind);

    private static void AssertRejectDecision(JsonElement proposals, string previewId)
    {
        var decision = Decision(proposals, previewId, "Rejected");
        Assert.Equal("Reject", decision.GetProperty("operation").GetString());
        Assert.Equal(Rationale, decision.GetProperty("rationale").GetProperty("text").GetString());
    }

    private static void AssertRejected((int ExitCode, JsonElement Envelope) result, AgentErrorCode error)
    {
        Assert.True(result.ExitCode == RejectedExitCode, result.Envelope.GetRawText());
        Assert.Equal(error.ToString(), result.Envelope.GetProperty("error").GetProperty("code").GetString());
    }
}
