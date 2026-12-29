using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises stored proposals through the Workbench's store-backed services.</summary>
public sealed class AgentWorkbenchStoredProposalTests : BunitContext
{
    private readonly ManualAgentTimeProvider _clock = new() { Zone = TimeZoneInfo.Utc };
    private readonly FakeAgentCliRunner _runner = new();

    /// <summary>Shows the stored card names and rationale with one status invocation.</summary>
    [Fact]
    public void OpenRun_StoredProposal_ShowsItsCards()
    {
        using var run = CreateRun();
        const string rationale = "Swap <Fixture First> for Fixture Second.";
        run.Preview(adds: [Card(Second)], removes: [Card(First)], rationale: rationale);
        _clock.Advance(run.State.RunSpec.Authorization.Budget.Deadline - _clock.GetUtcNow());
        Connect(run, AgentWorkbenchRunState.DeadlineExpired);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        var dock = page.FindAll(".stage-dock button").Single(button => button.TextContent.Trim().StartsWith("Proposal (", StringComparison.Ordinal));
        Assert.Equal("Proposal (1)", dock.TextContent.Trim());
        AgentWorkbenchPageTests.ClickAndWait(dock);

        var article = page.Find("#workbench-stage article");
        Assert.Contains("Fixture First", article.TextContent);
        Assert.Contains("Fixture Second", article.TextContent);
        Assert.Contains(article.QuerySelectorAll("p"), paragraph => paragraph.TextContent == rationale);
        Assert.Equal(new[] { "agent", "status", run.RunId }, Assert.Single(_runner.Invocations).Arguments);
    }

    /// <summary>Loads the candidate's strategic judgment from a stored proposal.</summary>
    [Fact]
    public async Task OpenRun_StoredProposalWithJudgment_KeepsJudgment()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)), AgentMode.Tune,
            goals: [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }], startTime: _clock.GetUtcNow());
        Connect(run);
        var store = new AgentRunStore(run.Root, Services.GetRequiredService<IAgentRunRootProbe>(), _clock);
        var names = Assert.IsAssignableFrom<IReadOnlyDictionary<Guid, string>>(Reader.ReadCardNames(run.RunGuid).Value);
        var workflow = new AgentRevisionWorkflow(store, new AgentDeckValidator(new ProposalCommanderFacts(), legalityCatalog: null), names);
        var changes = new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(Second)],
            Removes = [Card(First)]
        };
        const string reason = "The replacement provides another engine outlet.";
        var preview = await workflow.PreviewAsync(run.RunId, changes, baselineEvidence: null, rationale: null, resolveCards: null,
            strategicAssessments:
            [
                new AgentPreviewStrategicAssessment
                {
                    GoalIndex = 0,
                    Baseline = new() { Assessment = AgentQualitativeAssessment.Neutral, Reason = "One engine outlet." },
                    Candidate = new() { Assessment = AgentQualitativeAssessment.Favorable, Reason = reason }
                }
            ]);
        var stored = Assert.IsType<AgentRevisionPreview>(preview.Value);
        var goal = Assert.Single(stored.Evaluation.Goals);
        Assert.Contains(reason, goal.Reason);

        var proposal = Assert.Single((await LoadAsync(run)).Proposals);

        Assert.Equal(stored.Id, proposal.PreviewId);
        Assert.Equal(goal.Reason, Assert.Single(proposal.QualitativeJudgment));
        Assert.Equal(new[] { "agent", "status", run.RunId }, Assert.Single(_runner.Invocations).Arguments);
    }

    /// <summary>Preserves every stored proposal in reader order without starting a command.</summary>
    [Fact]
    public async Task RefreshProposals_TwoStoredProposals_KeepsBoth()
    {
        using var run = CreateRun();
        var first = run.Preview(adds: [Card(Second)], removes: [Card(First)]);
        Connect(run);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var opened = Assert.IsType<AgentWorkbenchSnapshot>(await coordinator.LoadAsync(run.RunId));
        Assert.Equal(first.Id, Assert.Single(opened.Proposals).PreviewId);

        run.AdvanceClock();
        var second = run.Preview(adds: [Card(Third)], removes: [Card(First)]);
        Assert.True(await coordinator.RefreshStoredProposalsAsync(run.RunId, CancellationToken.None));

        var refreshed = Assert.IsType<AgentWorkbenchSnapshot>(coordinator.GetSnapshot(run.RunId));
        Assert.Equal(new[] { first.Id, second.Id }, refreshed.Proposals.Select(proposal => proposal.PreviewId));
        Assert.Single(_runner.Invocations);
    }

    /// <summary>Returns the exact snapshot published to the coordinator cache.</summary>
    [Fact]
    public async Task LoadRun_StoredProposal_ReturnsTheCachedSnapshot()
    {
        using var run = CreateRun();
        var preview = run.Preview(adds: [Card(Second)], removes: [Card(First)]);
        Connect(run);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();

        var opened = Assert.IsType<AgentWorkbenchSnapshot>(await coordinator.LoadAsync(run.RunId));

        Assert.Equal(preview.Id, Assert.Single(opened.Proposals).PreviewId);
        Assert.Same(opened, coordinator.GetSnapshot(run.RunId));
    }

    /// <summary>Recomputes staleness for every pending source after the base advances.</summary>
    [Fact]
    public async Task LoadStatus_CurrentRevisionMoved_MapsEverySourceAgain()
    {
        using var run = CreateRun(withGoal: true);
        var first = Swap(run, Second);
        var second = Swap(run, Third);
        Connect(run);
        var before = await LoadAsync(run);
        Assert.Equal(2, before.Proposals.Count);
        Assert.All(before.Proposals, proposal => Assert.False(proposal.IsStale));

        run.AdvanceClock();
        var moving = Evaluate(run, run.Preview(adds: [Card(Second), Card(Third)], removes: [Card(First), Card(Land)]));
        run.Apply(moving);
        QueueStatus(run);

        var after = await LoadAsync(run);
        Assert.All(new[] { first, second }, preview =>
        {
            var proposal = Assert.Single(after.Proposals, item => item.PreviewId == preview.Id);
            Assert.Equal(AgentStoredProposalStatus.Superseded, proposal.Status);
            Assert.True(proposal.IsStale);
        });
        Assert.Same(after, Snapshot(run));
    }

    /// <summary>Replaces the in-memory source when a preview returns the same ID twice.</summary>
    [Fact]
    public async Task Preview_SamePreviewIdTwice_KeepsOneSource()
    {
        using var run = CreateRun();
        var agent = Connect(run);
        await LoadAsync(run);

        await PreviewAsync(run);
        var first = Assert.Single(Snapshot(run).Proposals);
        agent.PreviewCandidateId = Guid.NewGuid();
        await PreviewAsync(run);

        var second = Assert.Single(Snapshot(run).Proposals);
        Assert.Equal(first.PreviewId, second.PreviewId);
        Assert.Equal(agent.PreviewCandidateId.ToString(), second.CandidateRevisionId);
        Assert.Equal(AgentStoredProposalStatus.Pending, second.Status);
    }

    /// <summary>Inserts an in-memory preview beside a different stored proposal.</summary>
    [Fact]
    public async Task Preview_NextToStoredProposal_KeepsBoth()
    {
        using var run = CreateRun();
        var stored = Swap(run, Second);
        Connect(run);
        await LoadAsync(run);

        await PreviewAsync(run);

        Assert.Collection(Snapshot(run).Proposals,
            proposal => Assert.Equal(stored.Id, proposal.PreviewId),
            proposal =>
            {
                Assert.NotEqual(stored.Id, proposal.PreviewId);
                Assert.Null(proposal.BlobHash);
            });
    }

    /// <summary>Keeps the published snapshot when a real state file cannot be parsed.</summary>
    [Fact]
    public async Task RefreshProposals_UnreadableStore_KeepsLastSet()
    {
        using var run = CreateRun();
        Swap(run, Second);
        Connect(run);
        var before = await LoadAsync(run);
        File.WriteAllText(Path.Combine(run.RunDirectory, "state.json"), "{");

        Assert.Equal(AgentRunReadStatus.Unreadable, Reader.ReadProposals(run.RunGuid).Status);
        Assert.False(await RefreshAsync(run));
        Assert.Same(before, Snapshot(run));
    }

    /// <summary>Keeps the snapshot when proposals can be read but a new catalog blob cannot.</summary>
    [Fact]
    public async Task RefreshProposals_CardNamesUnreadable_KeepsLastSet()
    {
        using var run = CreateRun();
        Swap(run, Second);
        Connect(run);
        var before = await LoadAsync(run);
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard> { [Guid.NewGuid()] = new() { Name = "New catalog card" } });
        var store = new AgentRunStore(run.Root, Services.GetRequiredService<IAgentRunRootProbe>(), _clock);
        var added = store.AppendCatalogExtension(run.RunId, run.Initial.RevisionId,
            JsonSerializer.SerializeToElement(catalog, AgentRunStore.JsonOptions));
        var hash = Assert.Single(Assert.IsType<AgentRunState>(added.Value).CatalogExtensionHashes);
        File.WriteAllText(AgentRunStore.BlobPath(run.RunDirectory, hash), "{");

        Assert.Equal(AgentRunReadStatus.Ok, Reader.ReadProposals(run.RunGuid).Status);
        Assert.Equal(AgentRunReadStatus.Unreadable, Reader.ReadCardNames(run.RunGuid).Status);
        Assert.False(await RefreshAsync(run));
        Assert.Same(before, Snapshot(run));
    }

    /// <summary>Preserves a preview published while a status load reads the stored set.</summary>
    [Fact]
    public async Task LoadStatus_PreviewInsertedDuringTheRead_KeepsIt()
    {
        using var run = CreateRun();
        var stored = Swap(run, Second);
        var barrier = new StateReadBarrier();
        Connect(run, useFakeStatus: true, barrier: barrier);
        await LoadAsync(run);
        barrier.Arm();
        var loading = Coordinator.LoadAsync(run.RunId);
        string insertedId;
        try
        {
            Assert.Same(barrier.Captured.Task, await Task.WhenAny(barrier.Captured.Task, loading));
            await PreviewAsync(run);
            insertedId = Assert.Single(Snapshot(run).Proposals, proposal => proposal.BlobHash is null).PreviewId;
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        var loaded = Assert.IsType<AgentWorkbenchSnapshot>(await loading);
        Assert.Equal(new[] { stored.Id, insertedId }, loaded.Proposals.Select(proposal => proposal.PreviewId));
        Assert.Same(loaded, Snapshot(run));
    }

    /// <summary>Serializes proposal reads so an older snapshot cannot restore a rejected proposal.</summary>
    [Fact]
    public async Task Refresh_OlderReadEndsAfterADecision_KeepsTheDecision()
    {
        using var run = CreateRun();
        var preview = Swap(run, Second);
        var barrier = new StateReadBarrier();
        Connect(run, barrier: barrier);
        await LoadAsync(run);
        barrier.Arm();
        var older = RefreshAsync(run);
        Task<bool> newer;
        try
        {
            Assert.Same(barrier.Captured.Task, await Task.WhenAny(barrier.Captured.Task, older));
            run.Reject(preview.Id, "Owner rejected it.");
            newer = RefreshAsync(run);
            await Task.WhenAny(newer, Task.Delay(TimeSpan.FromMilliseconds(500)));
            Assert.False(newer.IsCompleted);
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        Assert.True(await older);
        Assert.True(await newer);
        var snapshot = Snapshot(run);
        Assert.Equal(AgentStoredProposalStatus.Rejected, Assert.Single(snapshot.Proposals).Status);
        AssertDecisionsDisabled(snapshot);
        AssertNoDecisionButtons(run);
    }

    /// <summary>Keeps the applied decision when a refresh captured a pending proposal before acceptance.</summary>
    [Fact]
    public async Task Refresh_OlderReadEndsAfterAnAccept_KeepsApplied()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var barrier = new StateReadBarrier();
        var agent = Connect(run, barrier: barrier);
        var displayed = await LoadAsync(run);
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(preview.Id, id.Value);
            run.Apply(preview);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Applied"));
        };

        await AssertOlderReadKeepsDecisionAsync(run, barrier, preview.Id, () => Coordinator.AcceptAsync(displayed, displayed.Proposals[0]),
            AgentStoredProposalStatus.Applied, "Applied");
    }

    /// <summary>A pending proposal read cannot overwrite an acceptance made before publication.</summary>
    [Fact]
    public async Task Refresh_PendingProposalReadFinishesAfterAccept_KeepsApplied()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var barrier = new StateReadBarrier();
        var agent = Connect(run, barrier: barrier);
        var displayed = await LoadAsync(run);
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(preview.Id, id.Value);
            run.Apply(preview);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Applied"));
        };

        // The fifth state read loads card names after the refresh already captured the pending proposals.
        await AssertOlderReadKeepsDecisionAsync(run, barrier, preview.Id, () => Coordinator.AcceptAsync(displayed, displayed.Proposals[0]),
            AgentStoredProposalStatus.Applied, "Applied", stateReadNumber: 5);
    }

    /// <summary>A pending proposal read cannot overwrite a rejection made before publication.</summary>
    [Fact]
    public async Task Refresh_PendingProposalReadFinishesAfterReject_KeepsRejectedWithRationale()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var barrier = new StateReadBarrier();
        var agent = Connect(run, barrier: barrier);
        var displayed = await LoadAsync(run);
        const string rationale = "Owner declined.";
        agent.RejectOverride = (request, context, _) =>
        {
            Assert.Equal(preview.Id, request.View.PreviewId.Value);
            run.Reject(preview.Id, request.Rationale);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected"));
        };

        await AssertOlderReadKeepsDecisionAsync(run, barrier, preview.Id, () => Coordinator.RejectAsync(displayed, displayed.Proposals[0], rationale),
            AgentStoredProposalStatus.Rejected, "Rejected", stateReadNumber: 5);
        var source = Assert.IsType<AgentProposalSource>(Coordinator.GetProposalSource(run.RunId, preview.Id));
        Assert.Equal(rationale, source.Decision?.Rationale);
    }

    /// <summary>Displays the newly resolved candidate when a rejected preview is stored again under the same ID.</summary>
    [Fact]
    public async Task Refresh_ProposalStoredAgainAfterAReject_ShowsThePendingProposal()
    {
        using var run = CreateRun();
        var agent = Connect(run);
        var store = new AgentRunStore(run.Root, Services.GetRequiredService<IAgentRunRootProbe>(), _clock);
        var names = Assert.IsAssignableFrom<IReadOnlyDictionary<Guid, string>>(Reader.ReadCardNames(run.RunGuid).Value);
        var unresolvedNames = new Dictionary<Guid, string>(names);
        Assert.True(unresolvedNames.Remove(Second));
        var validator = new AgentDeckValidator(new ProposalCommanderFacts(), legalityCatalog: null);
        var workflow = new AgentRevisionWorkflow(store, validator, unresolvedNames);
        var changes = new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(Second)],
            Removes = [Card(First)]
        };
        var first = Assert.IsType<AgentRevisionPreview>(workflow.Preview(run.RunId, changes).Value);
        var displayed = await LoadAsync(run);
        agent.RejectOverride = (request, context, _) =>
        {
            Assert.Equal(first.Id, request.View.PreviewId.Value);
            run.Reject(first.Id, request.Rationale);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected"));
        };
        QueueStatus(run);
        Assert.Equal("Rejected", (await Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined the unresolved candidate.")).Message);
        Assert.Equal(AgentStoredProposalStatus.Rejected, Assert.Single(Snapshot(run).Proposals).Status);

        var resolved = new AgentRevisionWorkflow(store, validator, names);
        var stored = await workflow.PreviewAsync(run.RunId, changes, baselineEvidence: null, rationale: null,
            resolveCards: (_, ids, _) =>
            {
                Assert.Equal(Second, Assert.Single(ids));
                return Task.FromResult(new AgentRunStoreResult<AgentRevisionWorkflow> { Value = resolved });
            });
        var second = Assert.IsType<AgentRevisionPreview>(stored.Value);
        Assert.Equal(first.Id, second.Id);
        Assert.NotEqual(first.Candidate.Revision.RevisionId, second.Candidate.Revision.RevisionId);
        Assert.Equal(AgentStoredProposalStatus.Pending, Reader.ReadProposal(run.RunGuid, second.Id).Value?.Status);

        Assert.True(await RefreshAsync(run));
        var proposal = Assert.Single(Snapshot(run).Proposals);
        Assert.Equal(second.Id, proposal.PreviewId);
        Assert.Equal(second.Candidate.Revision.RevisionId.ToString(), proposal.CandidateRevisionId);
        Assert.Equal(AgentStoredProposalStatus.Pending, proposal.Status);
    }

    /// <summary>Keeps the rejected decision when a refresh captured the proposal before a rollback restored its base.</summary>
    [Fact]
    public async Task Refresh_OlderReadReportsSupersededAfterAReject_KeepsRejected()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var barrier = new StateReadBarrier();
        var agent = Connect(run, barrier: barrier);
        var displayed = await LoadAsync(run);
        run.Apply(Evaluate(run, Swap(run, Third)));
        Assert.Equal(AgentStoredProposalStatus.Superseded, Reader.ReadProposal(run.RunGuid, preview.Id).Value?.Status);
        agent.RejectOverride = (request, context, _) =>
        {
            Assert.Equal(preview.Id, request.View.PreviewId.Value);
            Assert.Equal(preview.Changes.BaseRevisionId, run.Rollback().CurrentRevisionId);
            run.Reject(preview.Id, request.Rationale);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected"));
        };

        await AssertOlderReadKeepsDecisionAsync(run, barrier, preview.Id, () => Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined."),
            AgentStoredProposalStatus.Rejected, "Rejected");
    }

    /// <summary>Disables both page actions and rejects direct repeat decisions.</summary>
    [Fact]
    public async Task Refresh_RejectedSoleProposal_CannotBeDecidedAgain()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var pending = await LoadAsync(run);
        Assert.True(Coordinator.IsEnabled(pending, AgentWorkbenchOperation.Apply));
        Assert.True(Coordinator.IsEnabled(pending, AgentWorkbenchOperation.Reject));
        run.Reject(preview.Id, "Owner rejected it.");
        Assert.True(await RefreshAsync(run));
        agent.PreviewIdOverride = preview.Id;
        await PreviewAsync(run);
        var rejected = Snapshot(run);
        Assert.Equal(AgentStoredProposalStatus.Rejected, Assert.Single(rejected.Proposals).Status);
        AssertDecisionsDisabled(rejected);

        AssertNoDecisionButtons(run);

        agent.ApplyOverride = (_, _, _, _) => throw new InvalidOperationException("A rejected proposal reached Apply.");
        Assert.Equal("This action is unavailable.", (await Coordinator.AcceptAsync(rejected, rejected.Proposals[0])).Message);
        Assert.Equal("This action is unavailable.", (await Coordinator.RejectAsync(rejected, rejected.Proposals[0], "Try again.")).Message);
        Assert.Empty(agent.RejectRequests);
    }

    /// <summary>Sends the displayed proposal when a refresh replaces it before Accept.</summary>
    [Fact]
    public async Task Accept_ProposalReplacedBeforeDispatch_SendsTheShownToken()
    {
        using var run = CreateRun(withGoal: true);
        var first = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        Assert.True(Coordinator.IsEnabled(displayed, AgentWorkbenchOperation.Apply));
        await ReplaceSoleProposalAsync(run, first);
        QueueStatus(run);

        await Coordinator.AcceptAsync(displayed, displayed.Proposals[0]);

        AssertShownView(displayed, Assert.Single(agent.ApplyRequests));
    }

    /// <summary>Sends the displayed proposal when a refresh replaces it before Reject.</summary>
    [Fact]
    public async Task Reject_ProposalReplacedBeforeDispatch_SendsTheShownToken()
    {
        using var run = CreateRun();
        var first = Swap(run, Second);
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        Assert.True(Coordinator.IsEnabled(displayed, AgentWorkbenchOperation.Reject));
        await ReplaceSoleProposalAsync(run, first);
        QueueStatus(run);

        await Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined.");

        var request = Assert.Single(agent.RejectRequests);
        AssertShownView(displayed, request.View);
        Assert.Equal("Owner declined.", request.Rationale);
    }

    private static void AssertShownView(AgentWorkbenchSnapshot snapshot, AgentProposalViewToken view)
    {
        var proposal = Assert.Single(snapshot.Proposals);
        Assert.Equal(proposal.PreviewId, view.PreviewId.Value);
        Assert.Equal(proposal.BlobHash, view.PreviewBlobHash);
        Assert.Equal(Guid.Parse(snapshot.CurrentRevisionId!), view.CurrentRevisionId);
    }

    /// <summary>Shares the pending Accept only with another call for the same preview ID.</summary>
    [Fact]
    public async Task Accept_OtherProposalWhileAcceptRuns_CallsNoDecision()
    {
        using var run = CreateRun(withGoal: true);
        var first = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<AgentPreviewId>();
        agent.ApplyOverride = async (_, view, context, _) =>
        {
            var id = view.PreviewId;
            requests.Add(id);
            started.TrySetResult();
            await release.Task;
            return AgentWorkbenchResult.ExecutionFailure(context.OperationId, "First result");
        };

        QueueStatus(run);
        var accepting = Coordinator.AcceptAsync(displayed, displayed.Proposals[0]);
        Task<AgentWorkbenchResult> same;
        try
        {
            Assert.Same(started.Task, await Task.WhenAny(started.Task, accepting));
            same = Coordinator.AcceptAsync(displayed, displayed.Proposals[0]);
            Assert.Same(accepting, same);
            Assert.False(same.IsCompleted);

            await ReplaceSoleProposalAsync(run, first, evaluate: true);
            Assert.True(Assert.Single(Snapshot(run).Proposals).IsEligible);
            var latest = Snapshot(run);
            var other = Coordinator.AcceptAsync(latest, latest.Proposals[0]);
            Assert.True(other.IsCompletedSuccessfully);
            Assert.Equal("Another decision for this run is still running.", (await other).Message);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal("First result", (await accepting).Message);
        Assert.Equal("First result", (await same).Message);
        Assert.Equal(first.Id, Assert.Single(requests).Value);
    }

    /// <summary>Removes only the decided source when its run disappears from the store.</summary>
    [Fact]
    public async Task Decide_StoreHasNoSuchRun_RemovesOnlyTheDecidedSource()
    {
        using var run = CreateRun();
        var first = Swap(run, Second);
        var agent = Connect(run, useFakeStatus: true);
        var displayed = await LoadAsync(run);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.RejectOverride = async (request, context, _) =>
        {
            started.TrySetResult();
            await release.Task;
            Assert.Equal(first.Id, request.View.PreviewId.Value);
            Directory.Delete(run.RunDirectory, recursive: true);
            agent.StatusOverride = NoStatus();
            return AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected");
        };

        var rejecting = Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined.");
        var sibling = await PreviewWhileRejectingAsync(run, rejecting, started, release);
        Assert.Equal("Rejected", (await rejecting).Message);

        Assert.Equal(sibling, Assert.Single(Snapshot(run).Proposals).PreviewId);
    }

    /// <summary>Retains the set and marks the decided source when the store becomes unreadable.</summary>
    [Fact]
    public async Task Decide_StoreUnreadableAfterwards_KeepsTheSetAndMarksTheDecision()
    {
        using var run = CreateRun();
        var first = Swap(run, Second);
        var agent = Connect(run, useFakeStatus: true);
        var displayed = await LoadAsync(run);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.RejectOverride = async (request, context, _) =>
        {
            started.TrySetResult();
            await release.Task;
            Assert.Equal(first.Id, request.View.PreviewId.Value);
            File.WriteAllText(Path.Combine(run.RunDirectory, "state.json"), "{");
            agent.StatusOverride = NoStatus();
            return AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected");
        };

        var rejecting = Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined.");
        var sibling = await PreviewWhileRejectingAsync(run, rejecting, started, release);
        Assert.Equal("Rejected", (await rejecting).Message);

        Assert.Collection(Snapshot(run).Proposals,
            proposal =>
            {
                Assert.Equal(first.Id, proposal.PreviewId);
                Assert.Equal(AgentStoredProposalStatus.Rejected, proposal.Status);
            },
            proposal =>
            {
                Assert.Equal(sibling, proposal.PreviewId);
                Assert.Equal(AgentStoredProposalStatus.Pending, proposal.Status);
            });
    }

    /// <summary>Reads the stored decision and sibling after a disconnected status response.</summary>
    [Fact]
    public async Task Decide_ServiceNotConnectedAfterwards_StillReadsTheProposals()
    {
        using var run = CreateRun();
        var first = Swap(run, Second);
        var agent = Connect(run, useFakeStatus: true);
        var displayed = await LoadAsync(run);
        AgentRevisionPreview? sibling = null;
        agent.RejectOverride = (request, context, _) =>
        {
            run.Reject(request.View.PreviewId.Value!, request.Rationale);
            run.AdvanceClock();
            sibling = Swap(run, Third);
            agent.StatusOverride = AgentWorkbenchResult<AgentRunStatus>.NotConnected(context.OperationId, "Disconnected");
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected"));
        };

        Assert.Equal("Rejected", (await Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined.")).Message);

        AssertStoredRejectionAndSibling(run, first, Assert.IsType<AgentRevisionPreview>(sibling));
    }

    /// <summary>Reads the stored decision and sibling after status fails with an earlier status cached.</summary>
    [Fact]
    public async Task Decide_StatusFailsWithEarlierStatusKept_StillReadsTheProposals()
    {
        using var run = CreateRun();
        var first = Swap(run, Second);
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        AgentRevisionPreview? sibling = null;
        agent.RejectOverride = (request, context, _) =>
        {
            run.Reject(request.View.PreviewId.Value!, request.Rationale);
            run.AdvanceClock();
            sibling = Swap(run, Third);
            _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 1, StatusReply(run.RunGuid, run.Initial.RevisionId, ok: false)));
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected"));
        };

        Assert.Equal("Rejected", (await Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined.")).Message);

        Assert.True(Services.GetRequiredService<AgentWorkbenchReadStatus>().IsStale(run.RunGuid, AgentRunService.StatusKind));
        AssertStoredRejectionAndSibling(run, first, Assert.IsType<AgentRevisionPreview>(sibling));
    }

    /// <summary>Shows both pending sources when an Apply refusal records no decision.</summary>
    [Fact]
    public async Task Accept_RefusedWithoutARecord_KeepsEverySourceAsRead()
    {
        using var run = CreateRun(withGoal: true);
        var first = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        AgentRevisionPreview? sibling = null;
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(first.Id, id.Value);
            run.AdvanceClock();
            sibling = Swap(run, Third);
            return Task.FromResult(AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Refused"));
        };

        QueueStatus(run);
        Assert.Equal("Refused", (await Coordinator.AcceptAsync(displayed, displayed.Proposals[0])).Message);

        var expected = new[] { first.Id, Assert.IsType<AgentRevisionPreview>(sibling).Id };
        var snapshot = Snapshot(run);
        Assert.Equal(expected, snapshot.Proposals.Select(proposal => proposal.PreviewId));
        Assert.All(snapshot.Proposals, proposal => Assert.Equal(AgentStoredProposalStatus.Pending, proposal.Status));
        var stored = Assert.IsAssignableFrom<IReadOnlyList<AgentStoredProposal>>(Reader.ReadProposals(run.RunGuid).Value);
        Assert.All(stored, proposal => Assert.Null(proposal.Decision));
    }

    /// <summary>Shows the winning sibling and disables decisions after a stale Accept is refused.</summary>
    [Fact]
    public void Accept_RefusedBecauseBaseMoved_ShowsSupersededAndNoSecondDecision()
    {
        using var run = CreateRun(withGoal: true);
        var first = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        QueueStatus(run); // The active page refreshes status after detecting the recorded proposal reservation.
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        AgentWorkbenchPageTests.ClickAndWait(page.FindAll(".stage-dock button")
            .Single(button => button.TextContent.Trim() == "Proposal (1)"));

        run.AdvanceClock();
        var sibling = Evaluate(run, Swap(run, Third));
        run.Apply(sibling);
        QueueStatus(run);
        const string refusal = "The preview's base is no longer the current revision.";
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(first.Id, id.Value);
            var result = run.TryApply(first);
            Assert.Equal(AgentErrorCode.StaleRevision, result.Error);
            Assert.Equal(refusal, result.Diagnostic);
            return Task.FromResult(AgentWorkbenchResult.ExecutionFailure(context.OperationId, refusal));
        };

        Assert.False(page.FindAll(".stage-actions button")
            .Single(button => button.TextContent.Trim() == "Accept").HasAttribute("disabled"));
        AgentWorkbenchPageTests.ClickAndWait(page.FindAll(".stage-actions button")
            .Single(button => button.TextContent.Trim() == "Accept"));

        var snapshot = Snapshot(run);
        Assert.Equal(2, snapshot.Proposals.Count);
        Assert.Equal(AgentStoredProposalStatus.Superseded,
            snapshot.Proposals.Single(proposal => proposal.PreviewId == first.Id).Status);
        Assert.Equal(AgentStoredProposalStatus.Applied,
            snapshot.Proposals.Single(proposal => proposal.PreviewId == sibling.Id).Status);
        Assert.Equal(sibling.Candidate.Revision.RevisionId, Assert.Single(run.State.Decisions).RevisionId);
        AssertDecisionsDisabled(snapshot);
        Assert.DoesNotContain(page.FindAll(".stage-actions button:not([disabled])"),
            button => button.TextContent.Trim() is "Accept" or "Reject…");
        Assert.Contains(page.FindAll("[role='status']"), element => element.TextContent.Trim() == refusal);
    }

    /// <summary>Shows a store-recorded rejection even when the Apply service reports refusal.</summary>
    [Fact]
    public async Task Accept_RefusedWithStoredRejection_ShowsTheRejection()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(preview.Id, id.Value);
            var deadline = run.State.RunSpec.Authorization.Budget.Deadline;
            for (var time = run.Initial.CreatedAt; time < deadline; time = time.AddSeconds(1))
            {
                run.AdvanceClock();
            }

            Assert.Equal(AgentErrorCode.DeadlineExpired, run.TryApply(preview).Error);
            QueueStatus(run);
            return Task.FromResult(AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Refused"));
        };

        Assert.Equal("Refused", (await Coordinator.AcceptAsync(displayed, displayed.Proposals[0])).Message);

        var snapshot = Snapshot(run);
        var displayedProposal = Assert.Single(snapshot.Proposals);
        Assert.Equal(preview.Id, displayedProposal.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Rejected, displayedProposal.Status);
        var stored = Assert.IsAssignableFrom<IReadOnlyList<AgentStoredProposal>>(Reader.ReadProposals(run.RunGuid).Value);
        var rejected = Assert.Single(stored, proposal => proposal.Preview.Id == preview.Id);
        Assert.Equal(AgentErrorCode.DeadlineExpired, rejected.Decision?.RefusalCode);
        Assert.Equal("The sealed deadline has expired.", rejected.Decision?.Rationale);
        var source = Assert.IsType<AgentProposalSource>(Coordinator.GetProposalSource(snapshot.Run.RunId, preview.Id));
        Assert.Equal(rejected.Decision?.Rationale, source.Decision?.Rationale);
        AssertDecisionsDisabled(snapshot);
        AssertNoDecisionButtons(run);
    }

    /// <summary>Publishes an applied proposal while the status reload is blocked.</summary>
    [Fact]
    public async Task Accept_StatusReadStillRunning_ShowsAppliedAndSendsNoReject()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        Assert.True(Coordinator.IsEnabled(displayed, AgentWorkbenchOperation.Apply));
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(preview.Id, id.Value);
            run.Apply(preview);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Applied"));
        };

        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readsBeforeAccept = _runner.Invocations.Count;
        _runner.Enqueue(status.Task);
        var accepting = Coordinator.AcceptAsync(displayed, displayed.Proposals[0]);
        try
        {
            Assert.Equal(readsBeforeAccept + 1, _runner.Invocations.Count);
            Assert.False(accepting.IsCompleted);
            var snapshot = Snapshot(run);
            Assert.Equal(AgentStoredProposalStatus.Applied, Assert.Single(snapshot.Proposals).Status);
            AssertDecisionsDisabled(snapshot);

            var rejecting = Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Reject from the retained snapshot.");
            Assert.Empty(agent.RejectRequests);
            Assert.Equal("Another decision for this run is still running.", (await rejecting).Message);
        }
        finally
        {
            status.SetResult(StatusResult(run));
        }

        Assert.Equal("Applied", (await accepting).Message);
        Assert.Equal(AgentStoredProposalStatus.Applied, Reader.ReadProposal(run.RunGuid, preview.Id).Value?.Status);
    }

    /// <summary>Publishes a rejected proposal while the status reload is blocked.</summary>
    [Fact]
    public async Task Reject_StatusReadStillRunning_ShowsRejectedAndSendsNoAccept()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        Assert.True(Coordinator.IsEnabled(displayed, AgentWorkbenchOperation.Apply));
        Assert.True(Coordinator.IsEnabled(displayed, AgentWorkbenchOperation.Reject));
        agent.ApplyOverride = (_, _, _, _) => throw new InvalidOperationException("A rejected proposal reached Apply.");
        agent.RejectOverride = (request, context, _) =>
        {
            Assert.Equal(preview.Id, request.View.PreviewId.Value);
            run.Reject(preview.Id, request.Rationale);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected"));
        };

        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readsBeforeReject = _runner.Invocations.Count;
        _runner.Enqueue(status.Task);
        var rejecting = Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Owner declined.");
        try
        {
            Assert.Equal(readsBeforeReject + 1, _runner.Invocations.Count);
            Assert.False(rejecting.IsCompleted);
            var snapshot = Snapshot(run);
            Assert.Equal(AgentStoredProposalStatus.Rejected, Assert.Single(snapshot.Proposals).Status);
            AssertDecisionsDisabled(snapshot);
            Assert.Equal("Another decision for this run is still running.",
                (await Coordinator.AcceptAsync(displayed, displayed.Proposals[0])).Message);
        }
        finally
        {
            status.SetResult(StatusResult(run));
        }

        Assert.Equal("Rejected", (await rejecting).Message);
        Assert.Equal(AgentStoredProposalStatus.Rejected, Reader.ReadProposal(run.RunGuid, preview.Id).Value?.Status);
        var source = Assert.IsType<AgentProposalSource>(Coordinator.GetProposalSource(run.RunId, preview.Id));
        Assert.Equal("Owner declined.", source.Decision?.Rationale);
    }

    /// <summary>Keeps the applied status when cancellation prevents the reload.</summary>
    [Fact]
    public async Task Accept_CancelledAfterTheServiceSucceeds_ShowsApplied()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        using var cancellation = new CancellationTokenSource();
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(preview.Id, id.Value);
            run.Apply(preview);
            cancellation.Cancel();
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Applied"));
        };

        Assert.Equal("The operation was cancelled.", (await Coordinator.AcceptAsync(displayed, displayed.Proposals[0], cancellation.Token)).Message);

        var snapshot = Snapshot(run);
        Assert.Equal(AgentStoredProposalStatus.Applied, Assert.Single(snapshot.Proposals).Status);
        AssertDecisionsDisabled(snapshot);
    }

    /// <summary>Leaves a stored proposal pending when Apply fails without deciding it.</summary>
    [Fact]
    public async Task Accept_ServiceDidNotSucceed_LeavesTheProposalPending()
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(preview.Id, id.Value);
            return Task.FromResult(AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Apply failed."));
        };
        QueueStatus(run);

        Assert.Equal("Apply failed.", (await Coordinator.AcceptAsync(displayed, displayed.Proposals[0])).Message);

        var snapshot = Snapshot(run);
        Assert.Equal(AgentStoredProposalStatus.Pending, Assert.Single(snapshot.Proposals).Status);
        Assert.Equal(AgentStoredProposalStatus.Pending, Reader.ReadProposal(run.RunGuid, preview.Id).Value?.Status);
        Assert.True(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Apply));
        Assert.True(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Reject));
    }

    /// <summary>Opens a stored proposal with an incomplete evaluation and disables Accept.</summary>
    [Theory]
    [InlineData("gates")]
    [InlineData("goals")]
    [InlineData("tradeOffs")]
    [InlineData("gates[]")]
    [InlineData("goals[]")]
    [InlineData("evidenceIds")]
    [InlineData("tradeOffs[]")]
    [InlineData("goal")]
    public async Task OpenRun_StoredProposalWithNullGatesOrGoals_OpensWithAcceptUnavailable(string member)
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        RewriteStoredEvaluation(run, preview.Id, member);

        Connect(run);
        Assert.Equal(AgentRunReadStatus.Ok, Reader.ReadProposal(run.RunGuid, preview.Id).Status);
        var snapshot = await LoadAsync(run);
        var proposal = Assert.Single(snapshot.Proposals);
        Assert.Equal(preview.Id, proposal.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Pending, proposal.Status);
        Assert.Equal(AgentDisplayStatus.Unknown, proposal.GateStatus);
        Assert.False(proposal.IsEligible);
        Assert.False(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Apply));
        if (member is "goals" or "goal")
        {
            Assert.Empty(proposal.Goals);
        }
        else if (member == "goals[]")
        {
            Assert.Equal(preview.Evaluation.Goals.Count, proposal.Goals.Count);
        }
        else if (member == "gates[]")
        {
            Assert.Equal(preview.Evaluation.Gates.Count, proposal.Gates.Count);
        }
        else if (member == "tradeOffs")
        {
            Assert.Empty(proposal.TradeOffs);
        }
        else if (member == "tradeOffs[]")
        {
            Assert.Equal(preview.Evaluation.TradeOffs.Count, proposal.TradeOffs.Count);
        }
    }

    /// <summary>Opens the current revision and displays its readable evaluation rows.</summary>
    [Theory]
    [InlineData("gates")]
    [InlineData("goals")]
    [InlineData("gates[]")]
    [InlineData("goals[]")]
    public async Task OpenRun_AppliedRevisionWithNullGatesOrGoals_OpensTheRun(string member)
    {
        using var run = CreateRun(withGoal: true);
        var preview = Evaluate(run, Swap(run, Second));
        var state = run.Apply(preview);
        Connect(run);
        var original = Assert.IsType<AgentEvaluationResult>(
            Reader.ReadRevisionDetail(run.RunGuid, state.CurrentRevisionId).Value?.Evaluation);

        RewriteStoredEvaluation(run, preview.Id, member);

        var snapshot = await LoadAsync(run);
        Assert.True(snapshot.HasCurrentDeck);
        Assert.Equal(state.CurrentRevisionId.ToString(), snapshot.CurrentRevisionId);
        Assert.Equal(member == "gates" ? 0 : original.Gates.Count, snapshot.Gates.Count);
        Assert.Equal(member == "goals" ? 0 : original.Goals.Count, snapshot.Goals.Count);
    }

    /// <summary>Shows unknown export status for a historical evaluation with only a null gate.</summary>
    [Fact]
    public async Task HistoricalRevision_StoredEvaluationWithNullGate_ShowsUnknown()
    {
        using var run = CreateRun(withGoal: true);
        var revision = StoreHistoricalRevisionWithNullGate(run);
        var snapshot = await LoadAsync(run);

        var export = Assert.IsType<AgentRevisionExport>(
            await Coordinator.LoadRevisionExportAsync(snapshot, revision.ToString(), CancellationToken.None));

        Assert.Equal(revision.ToString(), export.RevisionId);
        Assert.Equal(AgentDisplayStatus.Unknown, export.Status);
    }

    /// <summary>Compares a historical revision whose evaluation has no readable gate evidence.</summary>
    [Fact]
    public async Task CompareRevisions_StoredEvaluationWithNullGate_ShowsGateEvidenceUnavailable()
    {
        using var run = CreateRun(withGoal: true);
        var revision = StoreHistoricalRevisionWithNullGate(run);
        var snapshot = await LoadAsync(run);

        QueueStatus(run);
        await Coordinator.CompareAsync(snapshot, revision.ToString());

        var comparison = Assert.Single(Snapshot(run).Comparisons);
        var view = Render<DeckFlow.Studio.Shared.Agent.RevisionComparison>(parameters =>
            parameters.Add(component => component.Comparison, comparison));
        Assert.Contains("Legality: not available for this comparison.", view.Markup);
        Assert.Contains("Required packages: not available for this comparison.", view.Markup);
    }

    /// <summary>Skips a null gate on the current revision, the first side of the comparison.</summary>
    [Fact]
    public async Task CompareRevisions_CurrentEvaluationWithNullGate_ShowsGateEvidenceUnavailable()
    {
        using var run = CreateRun(withGoal: true);
        var previous = run.State.CurrentRevisionId;
        var preview = Evaluate(run, Swap(run, Second));
        var current = run.Apply(preview).CurrentRevisionId;
        RewriteStoredEvaluation(run, preview.Id, "gates[null]");
        Connect(run);
        var evaluation = Assert.IsType<AgentEvaluationResult>(Reader.ReadRevisionDetail(run.RunGuid, current).Value?.Evaluation);
        Assert.Null(Assert.Single(evaluation.Gates));
        var snapshot = await LoadAsync(run);

        Assert.Equal(current.ToString(), snapshot.CurrentRevisionId);
        QueueStatus(run);
        await Coordinator.CompareAsync(snapshot, previous.ToString());

        var comparison = Assert.Single(Snapshot(run).Comparisons);
        var view = Render<DeckFlow.Studio.Shared.Agent.RevisionComparison>(parameters =>
            parameters.Add(component => component.Comparison, comparison));
        Assert.Contains("Legality: not available for this comparison.", view.Markup);
        Assert.Contains("Required packages: not available for this comparison.", view.Markup);
    }

    private Guid StoreHistoricalRevisionWithNullGate(AgentRunReaderFixture run)
    {
        var preview = Evaluate(run, Swap(run, Second));
        var revision = run.Apply(preview).CurrentRevisionId;
        run.Rollback();
        RewriteStoredEvaluation(run, preview.Id, "gates[null]");
        Connect(run);
        var evaluation = Assert.IsType<AgentEvaluationResult>(Reader.ReadRevisionDetail(run.RunGuid, revision).Value?.Evaluation);
        Assert.Null(Assert.Single(evaluation.Gates));
        return revision;
    }

    private static void RewriteStoredEvaluation(AgentRunReaderFixture run, string previewId, string member)
    {
        var state = run.State;
        var originalHash = state.RevisionPreviews[previewId];
        var originalPath = AgentRunStore.BlobPath(run.RunDirectory, originalHash);
        var stored = JsonNode.Parse(File.ReadAllBytes(originalPath))!;
        var evaluation = stored["evaluation"]!;
        switch (member)
        {
            case "gates[null]":
                evaluation["gates"] = new JsonArray((JsonNode?)null);
                break;
            case "gates[]":
            case "goals[]":
            case "tradeOffs[]":
                evaluation[member[..^2]]!.AsArray().Add((JsonNode?)null);
                break;
            case "evidenceIds":
            case "goal":
                evaluation["goals"]![0]![member] = null;
                break;
            default:
                evaluation[member] = null;
                break;
        }
        var bytes = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(stored));
        var hash = AgentHash.Sha256(bytes);
        var path = AgentRunStore.BlobPath(run.RunDirectory, hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);

        var previews = new Dictionary<string, string>(state.RevisionPreviews) { [previewId] = hash };
        var payload = JsonSerializer.SerializeToElement(state with
        {
            RevisionPreviews = previews,
            Decisions = state.Decisions.Select(decision =>
                decision.Operation == AgentOperation.Apply && decision.EvidenceHashes.Contains(originalHash)
                    ? decision with { EvidenceHashes = decision.EvidenceHashes.Select(value => value == originalHash ? hash : value).ToArray() }
                    : decision).ToArray(),
            BlobHashes = [.. state.BlobHashes, hash]
        }, AgentRunStore.JsonOptions);
        var sha256 = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        File.WriteAllBytes(Path.Combine(run.RunDirectory, "state.json"),
            JsonSerializer.SerializeToUtf8Bytes(new { sha256, payload }));
    }

    private AgentWorkbenchCoordinator Coordinator => Services.GetRequiredService<AgentWorkbenchCoordinator>();

    private AgentRunStoreReader Reader => Services.GetRequiredService<AgentRunStoreReader>();

    /// <summary>Loading stored proposals projects the recorded rejection and its pending alternative.</summary>
    [Fact]
    public async Task Projection_Load_FillsRoundAndLastDecision()
    {
        using var run = CreateRun();
        var rejected = Swap(run, Second);
        var pending = Swap(run, Third);
        run.Reject(rejected.Id, "Owner declined.");
        Connect(run);

        var snapshot = await LoadAsync(run);

        Assert.Equal(1, snapshot.UndecidedCount);
        Assert.Equal("Owner declined.", snapshot.LastDecision!.Reason);
        Assert.Equal(pending.Id, Assert.Single(snapshot.Proposals, proposal => proposal.IsInRound).PreviewId);
        var decided = Assert.Single(snapshot.Proposals, proposal => proposal.PreviewId == rejected.Id);
        Assert.Equal(AgentProposalDecisionOutcome.RejectedByOwner, decided.DecisionOutcome);
        Assert.Equal(snapshot.LastDecision.DecidedAt, decided.DecidedAt);
        Assert.Equal(snapshot.LastDecision.Reason, decided.DecisionReason);
    }

    /// <summary>Only measured goals contribute to the counts projected from a local preview.</summary>
    [Fact]
    public async Task Projection_MixedGoals_CountsMeasuredGoalsOnly()
    {
        using var run = CreateRun();
        var agent = Connect(run);
        await LoadAsync(run);
        var measured = new AgentGoal { Kind = AgentGoalKind.Castability, Floor = 50 };
        agent.PreviewEvaluation = new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Mixed goals.",
            Goals =
            [
                new()
                {
                    GoalIndex = 0, Goal = measured, Status = AgentGoalEvaluationStatus.Improved, Reason = "Met.",
                    MeetsBounds = true, Measurement = new() { Before = 60, After = 70, Status = AgentEvidenceStatus.Available }
                },
                new()
                {
                    GoalIndex = 1, Goal = measured, Status = AgentGoalEvaluationStatus.Neutral, Reason = "Unmet.",
                    MeetsBounds = false, Measurement = new() { Before = 20, After = 20, Status = AgentEvidenceStatus.Available }
                },
                new() { GoalIndex = 2, Goal = measured, Status = AgentGoalEvaluationStatus.Unknown, Reason = "Unknown." },
                new()
                {
                    GoalIndex = 3, Goal = new() { Kind = AgentGoalKind.StrategicAssessment },
                    Status = AgentGoalEvaluationStatus.Assessed, Reason = "Favorable.",
                    CandidateAssessment = AgentQualitativeAssessment.Favorable
                }
            ]
        };

        await PreviewAsync(run);

        var snapshot = Snapshot(run);
        Assert.Equal(1, snapshot.UndecidedCount);
        Assert.Null(snapshot.LastDecision);
        var proposal = Assert.Single(snapshot.Proposals);
        Assert.True(proposal.IsInRound);
        Assert.Equal(3, proposal.GoalsMeasured);
        Assert.Equal(1, proposal.GoalsMetBefore);
        Assert.Equal(1, proposal.GoalsMetAfter);
        Assert.Equal(1, proposal.GoalsNotKnownBefore);
    }

    /// <summary>A local preview joins the stored alternative in the current round.</summary>
    [Fact]
    public async Task Projection_PreviewAdded_UpdatesUndecidedCount()
    {
        using var run = CreateRun();
        var stored = Swap(run, Second);
        Connect(run);
        var before = await LoadAsync(run);
        Assert.Equal(1, before.UndecidedCount);

        await PreviewAsync(run);

        var snapshot = Snapshot(run);
        Assert.Equal(2, snapshot.UndecidedCount);
        Assert.Null(snapshot.LastDecision);
        Assert.Contains(snapshot.Proposals, proposal => proposal.PreviewId == stored.Id);
        Assert.All(snapshot.Proposals, proposal => Assert.True(proposal.IsInRound));
    }

    /// <summary>A store refresh adds a new pending alternative to the round.</summary>
    [Fact]
    public async Task Projection_StoredProposalArrives_UpdatesUndecidedCount()
    {
        using var run = CreateRun();
        Swap(run, Second);
        Connect(run);
        var before = await LoadAsync(run);
        Assert.Equal(1, before.UndecidedCount);
        var added = Swap(run, Third);

        Assert.True(await RefreshAsync(run));

        var snapshot = Snapshot(run);
        Assert.Equal(2, snapshot.UndecidedCount);
        Assert.Null(snapshot.LastDecision);
        Assert.Contains(snapshot.Proposals, proposal => proposal.PreviewId == added.Id);
        Assert.All(snapshot.Proposals, proposal => Assert.True(proposal.IsInRound));
    }

    /// <summary>A store refresh projects an external accept against the revision it reads.</summary>
    [Fact]
    public async Task Projection_DecisionStoredElsewhere_UpdatesLastDecisionAndSiblings()
    {
        using var run = CreateRun(withGoal: true);
        var accepted = Evaluate(run, Swap(run, Second));
        var sibling = Swap(run, Third);
        Connect(run);
        await LoadAsync(run);

        run.Apply(accepted);
        Assert.True(await RefreshAsync(run));

        AssertAcceptedProjection(run, accepted, sibling);
        var added = run.Preview(adds: [Card(First)], removes: [Card(Second)]);
        Assert.True(await RefreshAsync(run));

        var snapshot = Snapshot(run);
        Assert.Equal(1, snapshot.UndecidedCount);
        Assert.Equal(added.Id, Assert.Single(snapshot.Proposals, proposal => proposal.IsInRound).PreviewId);
        Assert.Equal(AgentProposalDecisionOutcome.Accepted, snapshot.LastDecision!.Outcome);
    }

    /// <summary>Accepting through the coordinator projects the saved decision and its sibling.</summary>
    [Fact]
    public async Task Projection_OwnDecision_UpdatesLastDecisionAndSiblings()
    {
        using var run = CreateRun(withGoal: true);
        var accepted = Evaluate(run, Swap(run, Second));
        var agent = Connect(run);
        var displayed = await LoadAsync(run);
        AgentRevisionPreview? sibling = null;
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(accepted.Id, id.Value);
            sibling = Swap(run, Third);
            run.Apply(accepted);
            QueueStatus(run);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Applied"));
        };

        Assert.Equal("Applied", (await Coordinator.AcceptAsync(displayed, displayed.Proposals[0])).Message);

        AssertAcceptedProjection(run, accepted, Assert.IsType<AgentRevisionPreview>(sibling));
    }

    /// <summary>A successful decision with an unreadable store keeps the earlier recorded decision until recovery.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Projection_DecisionSucceedsAndReadFails_KeepsLastDecisionAndUnknownDetails(bool apply)
    {
        using var run = CreateRun(withGoal: true);
        var target = Evaluate(run, Swap(run, Second));
        var agent = Connect(run, useFakeStatus: true);
        var displayed = await LoadAsync(run);

        var prior = Swap(run, Third);
        run.Reject(prior.Id, "Earlier rejection.");
        run.AdvanceClock();

        var statePath = Path.Combine(run.RunDirectory, "state.json");
        byte[]? savedState = null;
        AgentLastDecision? previous = null;
        var expectedStatus = apply ? AgentStoredProposalStatus.Applied : AgentStoredProposalStatus.Rejected;
        var expectedOutcome = apply ? AgentProposalDecisionOutcome.Accepted : AgentProposalDecisionOutcome.RejectedByOwner;

        async Task<AgentWorkbenchResult> DecideAsync(AgentPreviewId id, AgentWorkbenchOperationContext context)
        {
            Assert.Equal(target.Id, id.Value);
            // The decision was dispatched from the cached single-proposal view. A feed refresh now sees the earlier Reject.
            Assert.True(await RefreshAsync(run));
            var before = Snapshot(run);
            Assert.Equal(1, before.UndecidedCount);
            Assert.Equal(target.Id, Assert.Single(before.Proposals, proposal => proposal.IsInRound).PreviewId);
            previous = Assert.IsType<AgentLastDecision>(before.LastDecision);
            Assert.Equal("Earlier rejection.", previous.Reason);

            if (apply)
            {
                run.Apply(target);
            }
            else
            {
                run.Reject(target.Id, "Later rejection.");
            }

            savedState = File.ReadAllBytes(statePath);
            File.WriteAllText(statePath, "{");
            agent.StatusOverride = NoStatus();
            return AgentWorkbenchResult.Succeeded(context.OperationId, "Decided");
        }

        agent.ApplyOverride = (_, view, context, _) => DecideAsync(view.PreviewId, context);
        agent.RejectOverride = (request, context, _) => DecideAsync(request.View.PreviewId, context);

        Assert.Equal("Decided", (await (apply ? Coordinator.AcceptAsync(displayed, displayed.Proposals[0])
            : Coordinator.RejectAsync(displayed, displayed.Proposals[0], "Later rejection."))).Message);

        var unreadable = Snapshot(run);
        Assert.Equal(0, unreadable.UndecidedCount);
        Assert.Equivalent(previous, unreadable.LastDecision, strict: true);
        Assert.All(unreadable.Proposals, proposal => Assert.False(proposal.IsInRound));
        var unrecorded = Assert.Single(unreadable.Proposals, proposal => proposal.PreviewId == target.Id);
        Assert.Equal(expectedStatus, unrecorded.Status);
        Assert.Null(unrecorded.DecisionOutcome);
        Assert.Null(unrecorded.DecidedAt);
        Assert.Null(unrecorded.DecisionReason);

        File.WriteAllBytes(statePath, Assert.IsType<byte[]>(savedState));
        Assert.True(await RefreshAsync(run));

        var recovered = Snapshot(run);
        Assert.Equal(0, recovered.UndecidedCount);
        Assert.All(recovered.Proposals, proposal => Assert.False(proposal.IsInRound));
        var last = Assert.IsType<AgentLastDecision>(recovered.LastDecision);
        var recorded = Assert.Single(recovered.Proposals, proposal => proposal.PreviewId == target.Id);
        Assert.Equal(expectedOutcome, last.Outcome);
        Assert.Equal(expectedOutcome, recorded.DecisionOutcome);
        Assert.Equal(last.DecidedAt, recorded.DecidedAt);
        Assert.NotNull(recorded.DecisionReason);
        Assert.Equal(last.Reason, recorded.DecisionReason);
    }

    private void AssertAcceptedProjection(AgentRunReaderFixture run, AgentRevisionPreview accepted, AgentRevisionPreview sibling)
    {
        var snapshot = Snapshot(run);
        Assert.Equal(0, snapshot.UndecidedCount);
        var candidate = accepted.Candidate.Revision.RevisionId;
        Assert.Equal(candidate.ToString(), snapshot.CurrentRevisionId);
        var superseded = Assert.Single(snapshot.Proposals, proposal => proposal.IsInRound);
        Assert.Equal(sibling.Id, superseded.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Superseded, superseded.Status);
        Assert.Equal(snapshot.Run.CurrentRevisionLabel, superseded.SupersededByLabel);
        var last = Assert.IsType<AgentLastDecision>(snapshot.LastDecision);
        Assert.Equal(AgentProposalDecisionOutcome.Accepted, last.Outcome);
        Assert.Equal(snapshot.Run.CurrentRevisionLabel, last.NewRevisionLabel);
        var decided = Assert.Single(snapshot.Proposals, proposal => proposal.PreviewId == accepted.Id);
        Assert.Equal<AgentCardChange>(decided.Adds, last.CardsIn);
        Assert.Equal<AgentCardChange>(decided.Removes, last.CardsOut);
    }

    private AgentRunReaderFixture CreateRun(bool withGoal = false) =>
        new(Deck(100, Card(First)), AgentMode.Tune,
            goals: withGoal ? [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }] : null,
            startTime: _clock.GetUtcNow());

    private FakeAgentServices Connect(AgentRunReaderFixture run, AgentWorkbenchRunState state = AgentWorkbenchRunState.Active,
        bool useFakeStatus = false, StateReadBarrier? barrier = null)
    {
        Services.AddStoreBackedAgentWorkbench(run.Root);
        JSInterop.SetupWorkbenchJs();
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IAgentCliRunner>(_runner);
        Services.AddScoped<NavRailState>();

        var deadline = run.State.RunSpec.Authorization.Budget.Deadline;
        var agent = new FakeAgentServices(AgentMode.Tune)
        {
            RunId = run.RunGuid,
            CurrentRevisionId = run.Initial.RevisionId,
            ReportedState = state,
            Deadline = deadline,
            PreviewStatus = new()
            {
                State = state,
                CurrentRevisionId = run.Initial.RevisionId,
                Deadline = deadline,
                Budget = new() { Observations = new(), Proposals = new(), AcceptedRevisions = new() }
            }
        };
        Services.AddSingleton<IAgentProposalService>(agent);
        if (useFakeStatus)
        {
            Services.AddSingleton<IAgentRunService>(agent);
        }
        else
        {
            QueueStatus(run, state);
        }

        if (barrier is not null)
        {
            Services.AddSingleton(provider => new AgentRunStoreReader(run.Root,
                provider.GetRequiredService<IAgentRunRootProbe>(), _clock, barrier.Read));
        }

        return agent;
    }

    private void QueueStatus(AgentRunReaderFixture run, AgentWorkbenchRunState state = AgentWorkbenchRunState.Active) =>
        _runner.Enqueue(StatusResult(run, state));

    private static AgentCliRunResult StatusResult(AgentRunReaderFixture run, AgentWorkbenchRunState state = AgentWorkbenchRunState.Active)
    {
        var reply = JsonNode.Parse(StatusReply(run.RunGuid, run.State.CurrentRevisionId))!;
        var status = reply["status"]!;
        status["state"] = state.ToString();
        status["deadline"] = run.State.RunSpec.Authorization.Budget.Deadline.ToString("O");
        return CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString());
    }

    private async Task<AgentWorkbenchSnapshot> LoadAsync(AgentRunReaderFixture run) =>
        Assert.IsType<AgentWorkbenchSnapshot>(await Coordinator.LoadAsync(run.RunId));

    private AgentWorkbenchSnapshot Snapshot(AgentRunReaderFixture run) =>
        Assert.IsType<AgentWorkbenchSnapshot>(Coordinator.GetSnapshot(run.RunId));

    private Task<bool> RefreshAsync(AgentRunReaderFixture run) =>
        Coordinator.RefreshStoredProposalsAsync(run.RunId, CancellationToken.None);

    private async Task PreviewAsync(AgentRunReaderFixture run)
    {
        var result = await Coordinator.PreviewAsync(new()
        {
            RunId = run.RunGuid,
            ChangeSet = new() { BaseRevisionId = run.Initial.RevisionId }
        });
        Assert.Equal("Success", result);
    }

    private static AgentRevisionPreview Swap(AgentRunReaderFixture run, Guid added) =>
        run.Preview(adds: [Card(added)], removes: [Card(First)]);

    private AgentRevisionPreview Evaluate(AgentRunReaderFixture run, AgentRevisionPreview preview) =>
        run.Evaluate(preview, 40, 60, observedAt: _clock.GetUtcNow());

    private async Task ReplaceSoleProposalAsync(AgentRunReaderFixture run, AgentRevisionPreview first, bool evaluate = false)
    {
        run.AdvanceClock();
        var second = Swap(run, Third);
        if (evaluate)
        {
            second = Evaluate(run, second);
        }

        var state = run.State;
        var previews = new Dictionary<string, string>(state.RevisionPreviews);
        Assert.True(previews.Remove(first.Id));
        var payload = JsonSerializer.SerializeToElement(state with { RevisionPreviews = previews }, AgentRunStore.JsonOptions);
        var sha256 = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        File.WriteAllBytes(Path.Combine(run.RunDirectory, "state.json"),
            JsonSerializer.SerializeToUtf8Bytes(new { sha256, payload }));
        Assert.True(await RefreshAsync(run));
        Assert.Equal(second.Id, Assert.Single(Snapshot(run).Proposals).PreviewId);
    }

    private async Task<string> PreviewWhileRejectingAsync(AgentRunReaderFixture run, Task<AgentWorkbenchResult> rejecting,
        TaskCompletionSource started, TaskCompletionSource release)
    {
        try
        {
            Assert.Same(started.Task, await Task.WhenAny(started.Task, rejecting));
            await PreviewAsync(run);
            return Assert.Single(Snapshot(run).Proposals, proposal => proposal.BlobHash is null).PreviewId;
        }
        finally
        {
            release.TrySetResult();
        }
    }

    private static AgentWorkbenchResult<AgentRunStatus> NoStatus() =>
        new() { Outcome = AgentWorkbenchOutcome.Succeeded, Message = "No status returned." };

    private void AssertStoredRejectionAndSibling(AgentRunReaderFixture run, AgentRevisionPreview first, AgentRevisionPreview sibling)
    {
        Assert.Collection(Snapshot(run).Proposals,
            proposal =>
            {
                Assert.Equal(first.Id, proposal.PreviewId);
                Assert.Equal(AgentStoredProposalStatus.Rejected, proposal.Status);
            },
            proposal =>
            {
                Assert.Equal(sibling.Id, proposal.PreviewId);
                Assert.NotNull(proposal.BlobHash);
                Assert.Equal(AgentStoredProposalStatus.Pending, proposal.Status);
            });
    }

    private void AssertNoDecisionButtons(AgentRunReaderFixture run)
    {
        QueueStatus(run);
        QueueStatus(run); // The active page refreshes status after detecting the recorded proposal reservation.
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        using var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        var dock = page.FindAll(".stage-dock button").Single(button => button.TextContent.Trim() == "Proposal (0)");
        AgentWorkbenchPageTests.ClickAndWait(dock);
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
    }

    private void AssertDecisionsDisabled(AgentWorkbenchSnapshot snapshot)
    {
        Assert.False(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Apply));
        Assert.False(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Reject));
    }

    private async Task AssertOlderReadKeepsDecisionAsync(AgentRunReaderFixture run, StateReadBarrier barrier,
        string previewId, Func<Task<AgentWorkbenchResult>> decide, AgentStoredProposalStatus expectedStatus, string expectedMessage,
        int stateReadNumber = 1)
    {
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);
        barrier.Arm(stateReadNumber);
        var older = RefreshAsync(run);
        Task<AgentWorkbenchResult> decision;
        try
        {
            Assert.Same(barrier.Captured.Task, await Task.WhenAny(barrier.Captured.Task, older));
            decision = decide();
            Assert.False(decision.IsCompleted);
            Assert.Equal(expectedStatus, Snapshot(run).Proposals.Single(proposal => proposal.PreviewId == previewId).Status);
            barrier.Release.TrySetResult();

            Assert.True(await older);
            var snapshot = Snapshot(run);
            Assert.Equal(expectedStatus, snapshot.Proposals.Single(proposal => proposal.PreviewId == previewId).Status);
            AssertDecisionsDisabled(snapshot);
        }
        finally
        {
            barrier.Release.TrySetResult();
            status.SetResult(StatusResult(run));
        }

        Assert.Equal(expectedMessage, (await decision).Message);
    }

    private sealed class ProposalCommanderFacts : IAgentCommanderFacts
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == AgentRunReaderFixture.Commander
            ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] }
            : null;
    }

    private sealed class StateReadBarrier
    {
        private int _remainingStateReads;

        internal TaskCompletionSource Captured { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Arm(int stateReadNumber = 1) => Volatile.Write(ref _remainingStateReads, stateReadNumber);

        internal byte[] Read(string path)
        {
            var bytes = AgentRunStore.ReadSharedBytes(path);
            if (Path.GetFileName(path) == "state.json" && Volatile.Read(ref _remainingStateReads) > 0
                && Interlocked.Decrement(ref _remainingStateReads) == 0)
            {
                Captured.TrySetResult();
                Release.Task.GetAwaiter().GetResult();
            }

            return bytes;
        }
    }
}
