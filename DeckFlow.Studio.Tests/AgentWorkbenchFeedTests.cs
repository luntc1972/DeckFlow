using System.Reflection;
using System.Text.Json.Nodes;
using Bunit;
using Bunit.TestDoubles;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises the Workbench feed using stored runs and a manual clock.</summary>
public sealed class AgentWorkbenchFeedTests : BunitContext
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private const BindingFlags PageMembers = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly ManualAgentTimeProvider _clock = new();
    private readonly FakeAgentCliRunner _runner = new();
    private int _stateReads;
    private Action<string, int>? _beforeStateRead;

    /// <summary>Configures optional feed storage for this circuit.</summary>
    public AgentWorkbenchFeedTests()
    {
        JSInterop.SetupWorkbenchJs();
    }

    /// <summary>Starts the feed after a completion refresh recovers a failed initial status read.</summary>
    [Fact]
    public async Task Load_FirstStatusFailsAndCommandEndsBeforeLoadReturns_ArmsTheFeed()
    {
        using var run = CreateRun();
        ConfigureRunServices(run);
        var first = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(first.Task);
        _runner.Enqueue(Status(run));
        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        using var command = registry.TryBegin(new(Guid.NewGuid(), run.RunGuid, "apply", _clock.GetUtcNow()), out _)!;
        var page = RenderRun(run);

        page.WaitForAssertion(() => Assert.Single(_runner.Invocations));
        await page.InvokeAsync(() => command.Dispose());
        await page.InvokeAsync(() => { });
        first.SetResult(CliResult(AgentCliCompletion.Exited, 1, string.Empty));
        page.WaitForAssertion(() => Assert.NotNull(Snapshot(page)));
        await page.Instance.CompletionRefresh;
        Assert.Equal(2, _runner.Invocations.Count);

        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
        StoreProposal(run);
        await TickAsync(page);

        Assert.StartsWith("Proposal (1)", ProposalButton(page).TextContent);
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Publishes the loaded budget when a feed check overlaps the first-action status refresh.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstAction_StatusRefreshOverlapsFeedCheck_ShowsTheLoadedBudget(bool feedInFlight)
    {
        using var run = CreateRun();
        ConfigureRunServices(run);
        _runner.Enqueue(Status(run));
        var page = RenderRun(run);
        var firstActionInterval = TimeSpan.FromSeconds(5);
        await _clock.WaitForTimerAsync(firstActionInterval);
        await _clock.WaitForTimerAsync(Interval);
        await TickAsync(page);
        Assert.Equal(0, ProposalsUsed(page));
        var initial = Snapshot(page);
        StoreProposal(run);
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);

        try
        {
            if (feedInFlight)
            {
                using var hold = HoldRead(offset: 2);
                var check = Poller(page).CheckNowAsync();
                await hold.Entered.Task;
                await page.InvokeAsync(() => _clock.Advance(firstActionInterval - Interval));
                page.WaitForAssertion(() => Assert.Equal("The agent recorded its first action.",
                    page.Find(".run-launch-waiting").TextContent));
                hold.Dispose();
                await check;
                Assert.NotSame(initial, Snapshot(page));
                Assert.Equal(0, ProposalsUsed(page));
            }
            else
            {
                await page.InvokeAsync(() => _clock.Advance(firstActionInterval - Interval));
            }

            page.WaitForAssertion(() => Assert.Equal("The agent recorded its first action.",
                page.Find(".run-launch-waiting").TextContent));
        }
        finally
        {
            status.TrySetResult(Status(run));
        }

        page.WaitForAssertion(() =>
        {
            Assert.Equal(2, _runner.Invocations.Count);
            Assert.Equal(1, ProposalsUsed(page));
            Assert.Contains(page.FindAll(".budget-entry"), entry => entry.TextContent == "11 proposals left");
        });
    }

    /// <summary>Discards a completed status refresh after its first-action version has been superseded.</summary>
    [Fact]
    public async Task FirstAction_SupersededStatusRefresh_KeepsThePageSnapshot()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var initial = Assert.IsType<AgentWorkbenchSnapshot>(Snapshot(page));
        Assert.All(initial.Budget, counter => Assert.Equal(0, counter.Used));
        StoreProposal(run);
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);
        Task refresh = Task.CompletedTask;

        try
        {
            await page.InvokeAsync(() =>
            {
                refresh = (Task)typeof(AgentWorkbench).GetMethod("ApplyFirstActionAsync", PageMembers)!
                    .Invoke(page.Instance, [initial, true, false])!;
                Assert.False(refresh.IsCompleted);
                typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(page.Instance, null);
            });
        }
        finally
        {
            status.TrySetResult(Status(run));
        }

        await refresh;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var refreshed = Assert.IsType<AgentWorkbenchSnapshot>(coordinator.GetSnapshot(run.RunId));
        Assert.NotSame(initial, refreshed);
        Assert.Same(initial, Snapshot(page));
    }

    /// <summary>Detects the first action after a command ends even if the feed replaces the loaded snapshot.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstAction_FeedUpdateDuringReadAfterCommandEnds_DoesNotStayWaiting(bool updateDuringRead)
    {
        using var run = CreateRun();
        ConfigureRunServices(run);
        _runner.Enqueue(Status(run));
        var page = RenderRun(run);
        var firstActionInterval = TimeSpan.FromSeconds(5);
        await _clock.WaitForTimerAsync(firstActionInterval);
        await _clock.WaitForTimerAsync(Interval);
        page.WaitForAssertion(() => Assert.Equal("Waiting for the agent's first recorded action.",
            page.Find(".run-launch-waiting").TextContent));

        var initial = Snapshot(page);
        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        using var command = registry.TryBegin(new(Guid.NewGuid(), run.RunGuid, "apply", _clock.GetUtcNow()), out _)!;
        _runner.Enqueue(Status(run));
        // Completion loads the snapshot before it starts the first-action state read.
        using var hold = HoldReadUntil(_ => !ReferenceEquals(initial, Snapshot(page)));
        await page.InvokeAsync(() => command.Dispose());
        await hold.Entered.Task;
        var loaded = Assert.IsType<AgentWorkbenchSnapshot>(Snapshot(page));
        try
        {
            StoreProposal(run);
            _runner.Enqueue(Status(run));
            if (updateDuringRead)
            {
                await CheckWithoutCliAsync(page);
                Assert.NotSame(loaded, Snapshot(page));
            }
        }
        finally
        {
            hold.Dispose();
        }

        await page.Instance.CompletionRefresh;
        var due = _clock.GetUtcNow() + firstActionInterval;
        if (_clock.IsTimerArmedAt(due))
        {
            await page.InvokeAsync(() => _clock.FireOneShotTimerAt(due));
        }

        page.WaitForAssertion(() => Assert.Equal("The agent recorded its first action.",
            page.Find(".run-launch-waiting").TextContent));
    }

    /// <summary>Shows an externally stored proposal and checks that the CLI runner was idle.</summary>
    [Fact]
    public async Task Feed_ProposalStoredWhilePageIsOpen_ShowsItWithoutClick()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        await page.InvokeAsync(() => ProposalButton(page).ClickAsync(new MouseEventArgs()));
        var invocations = _runner.Invocations.Count;

        StoreProposal(run);
        await TickAsync(page);

        Assert.StartsWith("Proposal (1)", ProposalButton(page).TextContent);
        Assert.Contains("Fixture First", Stage(page));
        Assert.Contains("Fixture Second", Stage(page));
        Assert.Equal(invocations, _runner.Invocations.Count);
    }

    /// <summary>Updates the proposal count while keeping the Chat view open.</summary>
    [Fact]
    public async Task Feed_ProposalStoredWhileChatIsOpen_UpdatesTheCountAndKeepsTheView()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        Assert.Equal("Chat", page.Find("#workbench-stage-heading").TextContent);

        StoreProposal(run);
        await TickAsync(page);

        Assert.StartsWith("Proposal (1)", ProposalButton(page).TextContent);
        Assert.Equal("Chat", page.Find("#workbench-stage-heading").TextContent);
    }

    /// <summary>Shows a rejection stored by another process and disables the decision controls.</summary>
    [Fact]
    public async Task Feed_DecisionStoredWhilePageIsOpen_UpdatesProposal()
    {
        using var run = CreateRun();
        var proposal = StoreProposal(run);
        using var page = await RenderRunAsync(run, new FakeAgentServices(AgentMode.Tune));
        Assert.False(page.Find(".decision-reject").HasAttribute("disabled"));

        run.Reject(proposal.Id, "Reject from the terminal.");
        await TickAsync(page);

        Assert.Equal(AgentStoredProposalStatus.Rejected, page.FindComponent<ProposalCard>().Instance.Proposal.Status);
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
    }

    /// <summary>Retries a failed proposal read without requiring another store write.</summary>
    [Fact]
    public async Task Feed_ProposalReadFailsOnce_ShowsItAtTheNextCheck()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        await page.InvokeAsync(() => ProposalButton(page).ClickAsync(new MouseEventArgs()));
        await TickAsync(page);
        var failedRead = _stateReads + 3;
        _beforeStateRead = (_, read) =>
        {
            if (read == failedRead)
            {
                throw new IOException();
            }
        };

        StoreProposal(run);
        await TickAsync(page, count: 3);
        Assert.StartsWith("Proposal (0)", ProposalButton(page).TextContent);

        await TickAsync(page, count: 4);
        Assert.StartsWith("Proposal (1)", ProposalButton(page).TextContent);
        Assert.Contains("Fixture Second", Stage(page));
    }

    /// <summary>Preserves the selected proposal and its typed reason when a proposal sorts earlier.</summary>
    [Fact]
    public async Task Arrival_WhileProposalIsOpenAndReasonTyped_KeepsBoth()
    {
        using var run = CreateRun();
        using var seed = CreateRun(runId: run.RunGuid);
        var changes = new[] { (Card: Second, Preview: StoreProposal(seed, Second)), (Card: Third, Preview: StoreProposal(seed, Third)) }
            .OrderBy(entry => entry.Preview.Id, StringComparer.Ordinal).ToArray();
        var firstShown = StoreProposal(run, changes[1].Card);
        Assert.Equal(changes[1].Preview.Id, firstShown.Id);
        using var page = await RenderRunAsync(run);
        var actions = page.FindComponent<ProposalActions>().Instance;
        await page.Find(".decision-reject").ClickAsync(new MouseEventArgs());
        page.Find("input[maxlength='2048']").Input("Keep this rejection reason.");

        var arrival = StoreProposal(run, changes[0].Card);
        await TickAsync(page);

        Assert.Equal(firstShown.Candidate.Revision.CreatedAt, arrival.Candidate.Revision.CreatedAt);
        Assert.Equal(arrival.Id, Snapshot(page)!.Proposals[0].PreviewId);
        Assert.Equal("true", Entry(page, firstShown.Id).GetAttribute("aria-pressed"));
        Assert.Same(actions, page.FindComponent<ProposalActions>().Instance);
        Assert.Equal("Keep this rejection reason.", page.Find("input[maxlength='2048']").GetAttribute("value"));
    }

    /// <summary>Discards an in-flight update when the owner returns to the same run.</summary>
    [Fact]
    public async Task Feed_SameRunReopenedDuringCallback_DropsTheOldUpdate()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var page = await RenderRunAsync(run);
        StoreProposal(run);
        using var hold = HoldRead(offset: 2);
        var oldCheck = Poller(page).CheckNowAsync();

        Task reload;
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await hold.Entered.Task;
            _runner.Enqueue(Status(other));
            await OpenAsync(page, other);

            _runner.Enqueue(status.Task);
            reload = await BeginOpenAsync(page, run);
        }
        finally
        {
            hold.Dispose();
        }

        try
        {
            await oldCheck;
            Assert.Null(Snapshot(page));
            Assert.False(Field<bool>(page, "_feedHandled"));
            Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
        }
        finally
        {
            status.TrySetResult(Status(run));
        }

        await reload;
        await RenderCurrentStateAsync(page);
        StoreProposal(run, Third);
        await TickAsync(page, count: 4);
        Assert.StartsWith("Proposal (2)", ProposalButton(page).TextContent);
    }

    /// <summary>Rejects a delivery from the previous generation before refreshing the page.</summary>
    [Fact]
    public async Task Feed_SameRunReopenedBeforeTheCallbackBegins_DropsTheOldUpdate()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        StoreProposal(run);
        var generation = Field<long>(page, "_feedGeneration");
        var feed = Services.GetRequiredService<IAgentRunFeed>();
        var before = feed.Read(run.RunGuid, null);
        var check = Services.GetRequiredService<AgentRunFeedProducer>().Check(run.RunGuid);
        var update = feed.Read(run.RunGuid, new AgentRunFeedCursor { Epoch = before.Epoch, Sequence = before.LatestSequence });
        Assert.Single(update.Events);
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);
        var reload = await BeginOpenAsync(page, run);

        try
        {
            Assert.False(reload.IsCompleted);
            var reads = _stateReads;
            Assert.False(await page.Instance.HandleFeedUpdateAsync(generation, check, update));
            Assert.Equal(reads, _stateReads);
            Assert.Null(Snapshot(page));
            Assert.False(Field<bool>(page, "_feedHandled"));
        }
        finally
        {
            status.TrySetResult(Status(run));
        }

        await reload;
        await RenderCurrentStateAsync(page);
        StoreProposal(run, Third);
        await TickAsync(page, count: 3);
        Assert.StartsWith("Proposal (2)", ProposalButton(page).TextContent);
    }

    /// <summary>Rejects the previous generation's update after the same run has finished reloading.</summary>
    [Fact]
    public async Task Feed_SameRunReopenedAndLoadedBeforeTheOldCallback_DropsTheOldUpdate()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var oldGeneration = Field<long>(page, "_feedGeneration");
        _runner.Enqueue(Status(run));
        await OpenAsync(page, run);
        var loaded = Assert.IsType<AgentWorkbenchSnapshot>(Snapshot(page));
        var generation = Field<long>(page, "_feedGeneration");
        Assert.NotEqual(oldGeneration, generation);
        Assert.Empty(loaded.Proposals);

        var (check, update) = RecordProposalUpdate(run);
        var reads = _stateReads;
        var renders = page.RenderCount;
        Assert.False(await page.Instance.HandleFeedUpdateAsync(oldGeneration, check, update));
        Assert.Equal(reads, _stateReads);
        Assert.Equal(renders, page.RenderCount);
        Assert.Same(loaded, Snapshot(page));

        Assert.True(await page.Instance.HandleFeedUpdateAsync(generation, check, update));
        Assert.StartsWith("Proposal (1)", ProposalButton(page).TextContent);
    }

    private (AgentRunFeedCheck Check, AgentRunFeedPage Update) RecordProposalUpdate(AgentRunReaderFixture run)
    {
        var feed = Services.GetRequiredService<IAgentRunFeed>();
        var before = feed.Read(run.RunGuid, null);
        StoreProposal(run);
        var check = Services.GetRequiredService<AgentRunFeedProducer>().Check(run.RunGuid);
        var update = feed.Read(run.RunGuid, new AgentRunFeedCursor { Epoch = before.Epoch, Sequence = before.LatestSequence });
        Assert.Single(update.Events);
        return (check, update);
    }

    /// <summary>Discards an in-flight update when the owner opens Setup.</summary>
    [Fact]
    public async Task Feed_SetupOpenedDuringCallback_DropsTheUpdate()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        StoreProposal(run);
        var oldSnapshot = Snapshot(page);
        using var hold = HoldRead(offset: 2);
        var check = Poller(page).CheckNowAsync();
        try
        {
            await hold.Entered.Task;
            await page.InvokeAsync(() =>
            {
                SetRunId(page, null);
                typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
            });
        }
        finally
        {
            hold.Dispose();
        }

        await check;
        Assert.Same(oldSnapshot, Snapshot(page));
        Assert.False(Field<bool>(page, "_feedHandled"));
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Stops feed checks when returning to the library from an open run.</summary>
    [Fact]
    public async Task OpenLibrary_StopsTheFeedPoller()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        await page.InvokeAsync(() => SetRunId(page, run.RunId));
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));

        var timerStatesAtNavigation = new List<bool>();
        Services.GetRequiredService<NavigationManager>().LocationChanged += (_, _) =>
            timerStatesAtNavigation.Add(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));

        await page.Find(".run-library-link").ClickAsync(new MouseEventArgs());

        Assert.False(Assert.Single(timerStatesAtNavigation));
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
        var reads = _stateReads;
        StoreProposal(run);
        await page.InvokeAsync(() => _clock.Advance(Interval));
        await Poller(page).CheckNowAsync();
        Assert.Equal(reads, _stateReads);
    }

    /// <summary>Stops feed checks when the owner continues an existing setup draft.</summary>
    [Fact]
    public async Task OpenSetup_WithExistingDraft_StopsTheFeedPoller()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = new DeckFlow.Studio.ViewModels.Agent.AgentRunDraftState();
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));

        var timerStatesAtNavigation = new List<bool>();
        Services.GetRequiredService<NavigationManager>().LocationChanged += (_, _) =>
            timerStatesAtNavigation.Add(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));

        await page.InvokeAsync(() =>
        {
            SetRunId(page, run.RunId);
            session.Draft = (draft, 1);
            typeof(AgentWorkbench).GetMethod("ShowSetupFromBanner", PageMembers)!.Invoke(page.Instance, null);
        });

        Assert.False(Assert.Single(timerStatesAtNavigation));
        Assert.True(session.SetupVisible);
        Assert.Same(draft, session.Draft!.Value.Fields);
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Checks only the newly opened run after switching runs.</summary>
    [Fact]
    public async Task Feed_OtherRunOpened_StopsChecksOfTheFirst()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var page = await RenderRunAsync(run);
        StoreProposal(run);
        _runner.Enqueue(Status(other));
        await OpenAsync(page, other);
        var paths = new List<string>();
        _beforeStateRead = (path, _) => paths.Add(path);

        await TickAsync(page, count: 3);

        Assert.NotEmpty(paths);
        Assert.All(paths, path => Assert.Equal(other.RunDirectory, Path.GetDirectoryName(path)));
        Assert.StartsWith("Proposal (0)", ProposalButton(page).TextContent);
    }

    /// <summary>Stops the feed when the command completion refresh removes the open snapshot.</summary>
    [Fact]
    public async Task CompletionRefresh_WithoutSnapshot_StopsTheFeedPoller()
    {
        using var run = CreateRun();
        ConfigureRunServices(run);
        var agent = new FakeAgentServices(AgentMode.Tune)
        {
            RunId = run.RunGuid,
            CurrentRevisionId = run.Initial.RevisionId
        };
        Services.AddSingleton<IAgentRunService>(agent);
        var page = RenderRun(run);
        await _clock.WaitForTimerAsync(Interval);
        Assert.NotNull(Snapshot(page));
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));

        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        using var command = registry.TryBegin(new(Guid.NewGuid(), run.RunGuid, "apply", _clock.GetUtcNow()), out _)!;
        var requests = agent.StatusRequests;
        agent.StatusMissing = true;
        await page.InvokeAsync(() => command.Dispose());
        await page.Instance.CompletionRefresh;

        Assert.Equal(requests + 1, agent.StatusRequests);
        Assert.Null(Snapshot(page));
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Suppresses rendering when the page is disposed during a feed read.</summary>
    [Fact]
    public async Task Dispose_DuringCheck_DoesNotRender()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        StoreProposal(run);
        using var hold = HoldRead(offset: 1);
        var check = Poller(page).CheckNowAsync();
        var renders = page.RenderCount;
        try
        {
            await hold.Entered.Task;
            await this.DisposeComponentsOnDispatcherAsync();
        }
        finally
        {
            hold.Dispose();
        }

        await check;
        Assert.Equal(renders, page.RenderCount);
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Ignores a delivered feed update after disposal, even with a matching generation.</summary>
    [Fact]
    public async Task Feed_CallbackAfterDisposal_DoesNotChangeThePage()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var instance = page.Instance;
        var (check, update) = RecordProposalUpdate(run);
        var snapshot = Snapshot(page);

        await this.DisposeComponentsOnDispatcherAsync();

        // Match the generation after disposal so the disposed guard is tested on its own.
        var generation = Field<long>(instance, "_feedGeneration");
        var reads = _stateReads;
        var renders = page.RenderCount;
        Assert.False(await instance.HandleFeedUpdateAsync(generation, check, update));
        Assert.Equal(reads, _stateReads);
        Assert.Equal(renders, page.RenderCount);
        Assert.Same(snapshot, Field<AgentWorkbenchSnapshot?>(instance, "_snapshot"));
    }

    /// <summary>Marks only the proposal stored after the last handled sequence.</summary>
    [Fact]
    public async Task Reload_SameStudioProcess_ResumesAfterStoredCursor()
    {
        using var run = CreateRun();
        var first = StoreProposal(run);
        var second = StoreProposal(run, Third);
        var ledger = new AgentRunFeedLedger();
        var cursor = SeedCursor(run, ledger);
        var third = StoreProposal(run, Land);
        var key = FeedKey(run);
        JSInterop.Setup<string?>("sessionStorage.getItem", key).SetResult(cursor.ToString());

        var page = await RenderRunAsync(run, ledger: ledger);
        await TickAsync(page);

        AssertFeedRead(run);
        var stored = Assert.Single(FeedWrites(run));
        var after = ledger.Read(run.RunGuid, cursor);
        Assert.Equal(third.Id, Assert.Single(after.Events).PreviewId);
        Assert.Equal((cursor with { Sequence = after.LatestSequence }).ToString(), stored.Arguments[1]);
        Assert.Equal(new[] { first.Id, second.Id, third.Id }.Order(StringComparer.Ordinal),
            Snapshot(page)!.Proposals.Select(proposal => proposal.PreviewId).Order(StringComparer.Ordinal));
        AssertMarked(page, third.Id);

        await TickAsync(page, count: 3);
        AssertMarked(page, third.Id);
        Assert.Single(FeedWrites(run));
        Assert.Equal("1 new proposal.", NewProposalNotice(page));
    }

    /// <summary>Uses the first storage event to distinguish a new proposal from re-evaluation.</summary>
    [Fact]
    public async Task Reload_KnownProposalEvaluatedAgain_GetsNoMarker()
    {
        using var run = CreateRun(withGoal: true);
        var known = run.Evaluate(StoreProposal(run), 20, 30);
        var ledger = new AgentRunFeedLedger();
        var cursor = SeedCursor(run, ledger);
        run.Evaluate(known, 20, 40);
        var fresh = StoreProposal(run, Third);
        JSInterop.Setup<string?>("sessionStorage.getItem", FeedKey(run)).SetResult(cursor.ToString());

        var page = await RenderRunAsync(run, ledger: ledger);
        await TickAsync(page);

        AssertFeedRead(run);
        Assert.Equal(new[] { known.Id, fresh.Id }.Order(StringComparer.Ordinal),
            ledger.Read(run.RunGuid, cursor).Events.Select(entry => entry.PreviewId!).Order(StringComparer.Ordinal));
        AssertMarked(page, fresh.Id);
    }

    /// <summary>Discards the first cursor read when the owner reopens its run.</summary>
    [Fact]
    public async Task Reload_SameRunReopenedDuringCursorRead_StartsOnePoller()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var key = FeedKey(run);
        var first = JSInterop.Setup<string?>("sessionStorage.getItem", key);
        _runner.Enqueue(Status(run));
        await OpenAsync(page, run);
        Assert.Single(first.Invocations);

        var second = JSInterop.Setup<string?>("sessionStorage.getItem", key);
        _runner.Enqueue(Status(run));
        await OpenAsync(page, run);
        Assert.Single(second.Invocations);

        var cursor = new AgentRunFeedCursor { Epoch = Guid.NewGuid(), Sequence = 2 };
        await page.InvokeAsync(() => second.SetResult(cursor.ToString()));
        await _clock.WaitForTimerAsync(Interval, count: 2);
        await page.InvokeAsync(async () =>
        {
            first.SetResult((cursor with { Sequence = 1 }).ToString());
            await Task.Yield();
        });

        Assert.Equal(3, FeedReads(run));
        Assert.Equal(cursor, Field<AgentRunFeedCursor>(page, "_feedCursor"));
        Assert.Equal(2L, (long)typeof(AgentRunFeedPoller).GetField("_arm", PageMembers)!.GetValue(Poller(page))!);
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Discards a cursor read that finishes after opening Setup for the same page parameters.</summary>
    [Fact]
    public async Task Reload_SetupOpenedDuringCursorRead_StartsNoPoller()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var held = JSInterop.Setup<string?>("sessionStorage.getItem", FeedKey(run));
        _runner.Enqueue(Status(run));
        await OpenAsync(page, run);
        Assert.Single(held.Invocations);

        await page.InvokeAsync(async () =>
        {
            var snapshot = Snapshot(page);
            Assert.Equal(run.RunId, snapshot?.Run.RunId);
            SetRunId(page, null);
            typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
            Assert.Same(snapshot, Snapshot(page));
            held.SetResult(null);
            await Task.Yield();
        });

        Assert.Equal(2, FeedReads(run));
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Uses the stored snapshot after a Studio restart changes the feed epoch.</summary>
    [Fact]
    public async Task Reload_AfterStudioRestart_ShowsStoredSetWithoutNewMarkers()
    {
        using var run = CreateRun();
        var first = StoreProposal(run);
        var cursor = SeedCursor(run, new AgentRunFeedLedger());
        var second = StoreProposal(run, Third);
        JSInterop.Setup<string?>("sessionStorage.getItem", FeedKey(run)).SetResult(cursor.ToString());

        var page = await RenderRunAsync(run);
        await TickAsync(page);

        AssertFeedRead(run);
        Assert.Equal(new[] { first.Id, second.Id }.Order(StringComparer.Ordinal),
            Snapshot(page)!.Proposals.Select(proposal => proposal.PreviewId).Order(StringComparer.Ordinal));
        AssertNoMarkers(page);
        Assert.True(AgentRunFeedCursor.TryParse((string?)Assert.Single(FeedWrites(run)).Arguments[1], out var written));
        Assert.NotEqual(cursor.Epoch, written!.Epoch);
    }

    /// <summary>Loads proposals even when the browser rejects both storage calls.</summary>
    [Fact]
    public async Task Reload_StorageUnavailable_ShowsStoredSet()
    {
        using var run = CreateRun();
        var stored = StoreProposal(run);
        var key = FeedKey(run);
        JSInterop.Setup<string?>("sessionStorage.getItem", key).SetException(new JSException("Storage unavailable."));
        JSInterop.SetupVoid("sessionStorage.setItem", invocation => Equals(invocation.Arguments[0], key))
            .SetException(new JSException("Storage unavailable."));

        var page = await RenderRunAsync(run);
        await TickAsync(page);

        AssertFeedRead(run);
        Assert.Single(FeedWrites(run));
        Assert.Equal(stored.Id, Assert.Single(Snapshot(page)!.Proposals).PreviewId);
        AssertNoMarkers(page);
    }

    /// <summary>Ignores malformed browser cursor text.</summary>
    [Fact]
    public async Task Reload_InvalidStoredCursor_ShowsStoredSet()
    {
        using var run = CreateRun();
        var stored = StoreProposal(run);
        JSInterop.Setup<string?>("sessionStorage.getItem", FeedKey(run)).SetResult("invalid cursor");

        var page = await RenderRunAsync(run);
        await TickAsync(page);

        AssertFeedRead(run);
        Assert.Equal(stored.Id, Assert.Single(Snapshot(page)!.Proposals).PreviewId);
        AssertNoMarkers(page);
    }

    /// <summary>Persists the cursor only after the retry successfully reads the proposal.</summary>
    [Fact]
    public async Task Update_NotHandled_DoesNotStoreTheCursor()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var failedRead = _stateReads + 2;
        _beforeStateRead = (_, read) =>
        {
            if (read == failedRead)
            {
                throw new IOException();
            }
        };
        var arrival = StoreProposal(run);

        await TickAsync(page);
        Assert.Empty(FeedWrites(run));
        Assert.Empty(Snapshot(page)!.Proposals);

        await TickAsync(page, count: 3);
        Assert.Single(FeedWrites(run));
        Assert.Equal(arrival.Id, Assert.Single(Snapshot(page)!.Proposals).PreviewId);
    }

    /// <summary>Clears the new marker and notice when the owner opens the arriving proposal.</summary>
    [Fact]
    public async Task Arrival_NewProposal_ShowsMarkerAndNotice()
    {
        using var run = CreateRun();
        StoreProposal(run);
        using var page = await RenderRunAsync(run);
        var arrival = StoreProposal(run, Third);
        await TickAsync(page);

        AssertMarked(page, arrival.Id);
        Assert.Equal("1 new proposal.", NewProposalNotice(page));
        await Entry(page, arrival.Id).ClickAsync(new MouseEventArgs());
        Assert.Equal(arrival.Id, page.FindComponent<ProposalCard>().Instance.Proposal.PreviewId);
        AssertNoMarkers(page);
        Assert.Null(NewProposalNotice(page));
    }

    /// <summary>Acknowledges only the selected alternative when two arrive together.</summary>
    [Fact]
    public async Task List_Select_ClearsOnlyThatNewMarker()
    {
        using var run = CreateRun();
        StoreProposal(run);
        using var page = await RenderRunAsync(run);
        var selected = StoreProposal(run, Third);
        var other = run.Preview(adds: [Card(Second), Card(Third)], removes: [Card(First), Card(Land)]);
        await TickAsync(page);

        Assert.Equal("New", Entry(page, selected.Id).QuerySelector(".badge")?.TextContent);
        Assert.Equal("New", Entry(page, other.Id).QuerySelector(".badge")?.TextContent);
        await Entry(page, selected.Id).ClickAsync(new MouseEventArgs());

        Assert.Equal("true", Entry(page, selected.Id).GetAttribute("aria-pressed"));
        Assert.Null(Entry(page, selected.Id).QuerySelector(".badge"));
        AssertMarked(page, other.Id);
    }

    /// <summary>Announces the first arrival in Chat and clears the marker when Proposal is selected.</summary>
    [Fact]
    public async Task Arrival_FirstProposalWhileChatIsOpen_ShowsMarkerAndNotice()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var arrival = StoreProposal(run);
        await TickAsync(page);

        Assert.Equal("Chat", page.Find("#workbench-stage-heading").TextContent);
        Assert.Equal("New", ProposalButton(page).QuerySelector(".badge")?.TextContent);
        Assert.Equal("1 new proposal.", NewProposalNotice(page));
        await page.InvokeAsync(() => ProposalButton(page).ClickAsync(new MouseEventArgs()));
        Assert.Equal(arrival.Id, page.FindComponent<ProposalCard>().Instance.Proposal.PreviewId);
        AssertNoMarkers(page);
        Assert.Null(NewProposalNotice(page));
    }

    /// <summary>Keeps the first arrival marked even when its card opens automatically.</summary>
    [Fact]
    public async Task Arrival_FirstProposalInTheEmptyProposalView_KeepsItsMarkerUntilOpened()
    {
        using var run = CreateRun();
        using var page = await RenderRunAsync(run);
        await page.InvokeAsync(() => ProposalButton(page).ClickAsync(new MouseEventArgs()));
        var arrival = StoreProposal(run);
        await TickAsync(page);

        Assert.Equal(arrival.Id, page.FindComponent<ProposalCard>().Instance.Proposal.PreviewId);
        AssertMarked(page, arrival.Id);
        await TickAsync(page, count: 3);
        AssertMarked(page, arrival.Id);
        await Entry(page, arrival.Id).ClickAsync(new MouseEventArgs());
        AssertNoMarkers(page);
    }

    /// <summary>Clears a marker when another process decides the proposal.</summary>
    [Fact]
    public async Task Arrival_MarkedProposalDecidedElsewhere_LosesItsMarker()
    {
        using var run = CreateRun();
        using var page = await RenderRunAsync(run);
        await page.InvokeAsync(() => ProposalButton(page).ClickAsync(new MouseEventArgs()));
        var arrival = StoreProposal(run);
        await TickAsync(page);
        AssertMarked(page, arrival.Id);

        run.Reject(arrival.Id, "Decided outside Studio.");
        await TickAsync(page, count: 3);

        AssertNoMarkers(page);
        Assert.Equal(AgentStoredProposalStatus.Rejected, page.FindComponent<ProposalCard>().Instance.Proposal.Status);
    }

    /// <summary>Refreshes a known proposal after re-evaluation without marking it new.</summary>
    [Fact]
    public async Task Arrival_KnownProposalEvaluatedAgain_GetsNoMarker()
    {
        using var run = CreateRun(withGoal: true);
        var known = run.Evaluate(StoreProposal(run), 20, 30);
        var page = await RenderRunAsync(run);
        await TickAsync(page);

        run.Evaluate(known, 20, 40);
        await TickAsync(page, count: 3);

        Assert.Equal(known.Id, Assert.Single(Snapshot(page)!.Proposals).PreviewId);
        Assert.Equal(2, FeedWrites(run).Count());
        AssertNoMarkers(page);
        Assert.Null(NewProposalNotice(page));
    }

    /// <summary>Shows the committed revision, deck and history using only the run store.</summary>
    [Fact]
    public async Task Feed_RevisionMoved_ShowsDeckAndHistoryWithoutACliCall()
    {
        using var run = CreateRun(withGoal: true);
        var page = await RenderRunAsync(run);
        var invocations = _runner.Invocations.Count;
        var revision = run.Apply(StoreApplicableProposal(run)).CurrentRevisionId;

        await CheckWithoutCliAsync(page);

        var snapshot = Snapshot(page)!;
        var entry = Assert.Single(snapshot.Revisions, entry => entry.Id == revision.ToString());
        Assert.Equal(revision.ToString(), snapshot.CurrentRevisionId);
        Assert.Equal($"Revision {revision.ToString("N")[..8]}", entry.Label);
        Assert.Contains(entry.Label, page.Find(".run-meta").TextContent);
        Assert.Contains(snapshot.Deck, row => row.Name == "Fixture Second");
        Assert.DoesNotContain(snapshot.Deck, row => row.Name == "Fixture First");
        await DockButton(page, "History").ClickAsync(new MouseEventArgs());
        Assert.Contains(entry.Label, Stage(page));
        Assert.Contains("Fixture Second", page.Find("#workbench-deck").TextContent);
        Assert.DoesNotContain("Fixture First", page.Find("#workbench-deck").TextContent);

        var newProposal = run.Preview(adds: [Card(Third)], removes: [Card(Second)]);
        await CheckWithoutCliAsync(page);
        var shown = Assert.Single(Snapshot(page)!.Proposals, proposal => proposal.PreviewId == newProposal.Id);
        Assert.Equal(AgentStoredProposalStatus.Pending, shown.Status);
        Assert.Equal(revision.ToString(), shown.BaseRevisionId);
        await CheckWithoutCliAsync(page);
        Assert.Equal(invocations, _runner.Invocations.Count);
    }

    /// <summary>Shows finalization of the current revision while leaving the owner's view open.</summary>
    [Fact]
    public async Task Feed_RunFinishedElsewhere_ShowsTheFinishedRunWithoutACliCall()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run, new FakeAgentServices(AgentMode.Tune));
        await CheckWithoutCliAsync(page);
        var invocations = _runner.Invocations.Count;
        var selectedView = page.Find(".stage-dock [aria-pressed='true']").TextContent;
        var finish = Assert.Single(page.FindAll("button"), button => button.TextContent.Trim() == "Finish run");
        Assert.False(finish.HasAttribute("disabled"));
        var finalized = run.Finish();

        await CheckWithoutCliAsync(page);

        var snapshot = Snapshot(page)!;
        var outcome = run.CreateReader().ReadOutcome(run.RunGuid).Value!;
        Assert.Equal(finalized.SelectedRevisionId, snapshot.SelectedFinalRevisionId);
        Assert.Equal(AgentWorkbenchRunState.Finalized, snapshot.Run.RunState);
        Assert.Equal("Finalized", page.Find(".run-state-pill").TextContent);
        Assert.Equal(outcome.StoppingReason, snapshot.StoppingReason);
        Assert.Equal(AgentRevisionExport.FormatFinishUncertainties(outcome.Uncertainties.Count), snapshot.FinishEvidenceGaps);
        Assert.Contains(page.FindAll("button[disabled]"), button => button.TextContent.Trim() == "Finish run");
        Assert.Equal(selectedView, page.Find(".stage-dock [aria-pressed='true']").TextContent);
        Assert.Equal(invocations, _runner.Invocations.Count);
    }

    /// <summary>Shows each rollback even when both return to the same base.</summary>
    [Fact]
    public async Task Feed_TwoRollbacksToTheSameBase_ShowsEachReturn()
    {
        using var run = CreateRun(withGoal: true);
        var page = await RenderRunAsync(run);
        var initial = Snapshot(page)!.CurrentRevisionId;

        foreach (var card in new[] { Second, Third })
        {
            var applied = run.Apply(StoreApplicableProposal(run, card));
            await CheckWithoutCliAsync(page);
            Assert.Equal(applied.CurrentRevisionId.ToString(), Snapshot(page)!.CurrentRevisionId);
            Assert.NotEqual(initial, Snapshot(page)!.CurrentRevisionId);

            run.Rollback();
            await CheckWithoutCliAsync(page);
            Assert.Equal(initial, Snapshot(page)!.CurrentRevisionId);
            Assert.Contains("Fixture First", page.Find("#workbench-deck").TextContent);
        }
    }

    /// <summary>Reads history when the revision returns to its previous value between checks.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Feed_ApplyAndRollbackBetweenChecks_ShowsTheRevisionInHistory(bool historyMarkKnown)
    {
        using var run = CreateRun(withGoal: true);
        var page = await RenderRunAsync(run);
        var initial = Snapshot(page)!.CurrentRevisionId;
        if (historyMarkKnown)
        {
            var first = run.Apply(StoreApplicableProposal(run)).CurrentRevisionId.ToString();
            run.Rollback();
            await CheckWithoutCliAsync(page);
            Assert.Contains(Snapshot(page)!.Revisions, entry => entry.Id == first);
        }

        var revision = run.Apply(StoreApplicableProposal(run, historyMarkKnown ? Third : Second)).CurrentRevisionId.ToString();
        run.Rollback();
        Assert.DoesNotContain(Snapshot(page)!.Revisions, entry => entry.Id == revision);

        await CheckWithoutCliAsync(page);

        Assert.Equal(initial, Snapshot(page)!.CurrentRevisionId);
        Assert.Contains(Snapshot(page)!.Revisions, entry => entry.Id == revision);
        Assert.Empty(page.FindAll("#workbench-run-changed"));
    }

    /// <summary>Keeps the proposal actions mounted when the displayed revision changes.</summary>
    [Fact]
    public async Task Feed_RevisionMovedWhileReasonTyped_KeepsReasonAndProposal()
    {
        using var run = CreateRun(withGoal: true);
        var proposal = StoreApplicableProposal(run);
        using var page = await RenderRunAsync(run);
        var actions = await TypeReasonAsync(page);

        var sibling = StoreApplicableProposal(run, Third);
        var revision = run.Apply(sibling).CurrentRevisionId;
        await CheckWithoutCliAsync(page);

        Assert.Equal(revision.ToString(), Snapshot(page)!.CurrentRevisionId);
        Assert.Equal(proposal.Id, Field<string>(page, "_proposalId"));
        var open = page.FindComponent<ProposalCard>().Instance.Proposal;
        Assert.Equal(proposal.Id, open.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Superseded, open.Status);
        Assert.Same(actions, page.FindComponent<ProposalActions>().Instance);
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject, input[maxlength='2048']"));
    }

    /// <summary>Restores the typed reason when rollback makes the open proposal pending again.</summary>
    [Fact]
    public async Task Feed_OpenProposalSupersededThenPendingAgain_KeepsTypedReason()
    {
        using var run = CreateRun(withGoal: true);
        var original = StoreApplicableProposal(run);
        using var page = await RenderRunAsync(run);
        var actions = await TypeReasonAsync(page);

        var sibling = StoreApplicableProposal(run, Third);
        run.Apply(sibling);
        await CheckWithoutCliAsync(page);

        var open = page.FindComponent<ProposalCard>().Instance.Proposal;
        Assert.Equal(original.Id, open.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Superseded, open.Status);
        Assert.Same(actions, page.FindComponent<ProposalActions>().Instance);
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject, input[maxlength='2048']"));

        run.Rollback();
        await CheckWithoutCliAsync(page);

        open = page.FindComponent<ProposalCard>().Instance.Proposal;
        Assert.Equal(original.Id, open.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Pending, open.Status);
        AssertTypedReason(page, actions);
        Assert.False(page.Find(".decision-reject").HasAttribute("disabled"));
    }

    /// <summary>Retries history or detail when a store read fails without another write.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Feed_RevisionReadFailsOnce_ShowsItAtTheNextCheck(int readOffset)
    {
        using var run = CreateRun(withGoal: true);
        var proposal = StoreApplicableProposal(run);
        var page = await RenderRunAsync(run);
        var before = Snapshot(page);
        var revision = run.Apply(proposal).CurrentRevisionId;
        var failedRead = _stateReads + readOffset;
        _beforeStateRead = (_, read) =>
        {
            if (read == failedRead)
            {
                throw new IOException();
            }
        };

        await CheckWithoutCliAsync(page);

        Assert.Same(before, Snapshot(page));
        Assert.Empty(page.FindAll("#workbench-run-changed"));

        await CheckWithoutCliAsync(page);

        var snapshot = Snapshot(page)!;
        Assert.Equal(revision.ToString(), snapshot.CurrentRevisionId);
        Assert.Contains(snapshot.Revisions, entry => entry.Id == revision.ToString());
        Assert.Contains("Fixture Second", page.Find("#workbench-deck").TextContent);
        Assert.Equal(AgentStoredProposalStatus.Applied, Assert.Single(snapshot.Proposals).Status);
        AssertRunChangedNotice(page);
    }

    /// <summary>Shows the changed-run notice in the action bar across Workbench views.</summary>
    [Fact]
    public async Task RunChangedNotice_RevisionMovedElsewhere_IsShownInEveryView()
    {
        using var run = CreateRun(withGoal: true);
        var page = await RenderRunAsync(run);
        run.Apply(StoreApplicableProposal(run));

        await CheckWithoutCliAsync(page);

        foreach (var view in new[] { "Chat", "Activity", "History", "Export" })
        {
            await DockButton(page, view).ClickAsync(new MouseEventArgs());
            AssertRunChangedNotice(page);
        }

        await page.InvokeAsync(() => ProposalButton(page).ClickAsync(new MouseEventArgs()));
        AssertRunChangedNotice(page);

        await page.InvokeAsync(() =>
        {
            var selectView = typeof(AgentWorkbench).GetMethod("SelectView", PageMembers)!;
            var comparison = Enum.Parse(selectView.GetParameters()[0].ParameterType, "Comparison");
            selectView.Invoke(page.Instance, [comparison]);
        });
        await RenderCurrentStateAsync(page);
        AssertRunChangedNotice(page);

        run.Rollback();
        await CheckWithoutCliAsync(page);

        Assert.Empty(page.FindAll("#workbench-run-changed"));
    }

    /// <summary>Shows an external finish notice except during a page command or its completion refresh.</summary>
    [Fact]
    public async Task RunChangedNotice_FinishedElsewhere_IsHiddenDuringCommandAndCompletionRefresh()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var finalized = run.Finish();
        await CheckWithoutCliAsync(page);
        AssertRunChangedNotice(page);

        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        using var command = registry.TryBegin(new(Guid.NewGuid(), run.RunGuid, "apply", _clock.GetUtcNow()), out _)!;
        await DockButton(page, "History").ClickAsync(new MouseEventArgs());
        Assert.Empty(page.FindAll("#workbench-run-changed"));

        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);
        try
        {
            await page.InvokeAsync(() => command.Dispose());
            await DockButton(page, "Activity").ClickAsync(new MouseEventArgs());
            Assert.Equal(2, _runner.Invocations.Count);
            Assert.False(page.Instance.CompletionRefresh.IsCompleted);
            Assert.Empty(page.FindAll("#workbench-run-changed"));
        }
        finally
        {
            // Why: Status(run) models an active run, but this refresh observes the completed finish.
            var reply = JsonNode.Parse(StatusReply(run.RunGuid, run.State.CurrentRevisionId))!;
            reply["status"]!["selectedRevisionId"] = finalized.SelectedRevisionId.ToString();
            status.TrySetResult(CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString()));
            await page.Instance.CompletionRefresh;
        }
    }

    /// <summary>Suppresses the notice while the owner's acceptance is pending and after its status loads.</summary>
    [Fact]
    public async Task RunChangedNotice_OwnDecision_IsNotShown()
    {
        using var run = CreateRun(withGoal: true);
        var proposal = run.Evaluate(StoreProposal(run), 40, 60, _clock.GetUtcNow());
        var stored = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new FakeAgentServices(AgentMode.Tune)
        {
            ApplyOverride = async (_, id, context, _) =>
            {
                Assert.Equal(proposal.Id, id.PreviewId.Value);
                run.Apply(proposal);
                stored.SetResult();
                await release.Task;
                return AgentWorkbenchResult.Succeeded(context.OperationId, "Accepted.");
            }
        };
        var page = await RenderRunAsync(run, agent);
        var accept = page.Find(".decision-accept");
        Assert.False(accept.HasAttribute("disabled"));
        var click = accept.ClickAsync(new MouseEventArgs());
        try
        {
            Assert.Same(stored.Task, await Task.WhenAny(stored.Task, click));
            await CheckWithoutCliAsync(page);
            Assert.Equal(run.State.CurrentRevisionId.ToString(), Snapshot(page)!.CurrentRevisionId);
            Assert.Empty(page.FindAll("#workbench-run-changed"));
        }
        finally
        {
            _runner.Enqueue(Status(run));
            release.TrySetResult();
            await click;
        }

        await CheckWithoutCliAsync(page);
        Assert.Empty(page.FindAll("#workbench-run-changed"));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Loads the current status once and preserves the open proposal and its reason.</summary>
    [Fact]
    public async Task ReloadStatus_Clicked_CallsStatusOnceAndKeepsViewAndReason()
    {
        using var run = CreateRun(withGoal: true);
        var proposal = StoreApplicableProposal(run);
        using var page = await RenderRunAsync(run);
        var actions = await TypeReasonAsync(page);
        var sibling = StoreApplicableProposal(run, Third);
        run.Apply(sibling);
        await CheckWithoutCliAsync(page);
        Assert.Equal(1, ProposalsUsed(page));
        var invocations = _runner.Invocations.Count;
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);

        var click = ReloadButton(page).ClickAsync(new MouseEventArgs());
        try
        {
            await page.InvokeAsync(() => Assert.True(ReloadButton(page).HasAttribute("disabled")));
            AssertSupersededReasonHidden();
        }
        finally
        {
            status.TrySetResult(Status(run));
            await click;
        }

        Assert.Equal("status", Assert.Single(_runner.Invocations.Skip(invocations)).ExpectedCommand);
        Assert.Equal(2, ProposalsUsed(page));
        Assert.Empty(page.FindAll("#workbench-run-changed"));
        Assert.Equal("Proposal review", page.Find("#workbench-stage-heading").TextContent);
        Assert.Equal(proposal.Id, Field<string>(page, "_proposalId"));
        AssertSupersededReasonHidden();

        run.Rollback();
        await CheckWithoutCliAsync(page);

        var restored = page.FindComponent<ProposalCard>().Instance.Proposal;
        Assert.Equal(proposal.Id, restored.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Pending, restored.Status);
        AssertTypedReason(page, actions);

        void AssertSupersededReasonHidden()
        {
            var open = page.FindComponent<ProposalCard>().Instance.Proposal;
            Assert.Equal(proposal.Id, open.PreviewId);
            Assert.Equal(AgentStoredProposalStatus.Superseded, open.Status);
            Assert.Same(actions, page.FindComponent<ProposalActions>().Instance);
            Assert.Empty(page.FindAll("input[maxlength='2048']"));
        }
    }

    /// <summary>Keeps a pending proposal's typed reason visible while its status reloads.</summary>
    [Fact]
    public async Task ReloadStatus_ProposalStillPending_KeepsReasonVisible()
    {
        using var run = CreateRun(withGoal: true);
        var proposal = StoreApplicableProposal(run);
        using var page = await RenderRunAsync(run);
        var actions = await TypeReasonAsync(page);

        run.Apply(StoreApplicableProposal(run, Third));
        await CheckWithoutCliAsync(page);
        _runner.Enqueue(Status(run));
        await page.InvokeAsync(() => ReloadButton(page).ClickAsync(new MouseEventArgs()));

        run.Rollback();
        await CheckWithoutCliAsync(page);
        AssertPendingReasonVisible();

        var invocations = _runner.Invocations.Count;
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);

        var click = page.InvokeAsync(() => ReloadButton(page).ClickAsync(new MouseEventArgs()));
        try
        {
            await page.InvokeAsync(() =>
            {
                Assert.True(ReloadButton(page).HasAttribute("disabled"));
                AssertPendingReasonVisible();
            });
        }
        finally
        {
            status.TrySetResult(Status(run));
            await click;
        }

        Assert.Equal("status", Assert.Single(_runner.Invocations.Skip(invocations)).ExpectedCommand);
        Assert.Empty(page.FindAll("#workbench-run-changed"));
        AssertPendingReasonVisible();

        void AssertPendingReasonVisible()
        {
            var open = page.FindComponent<ProposalCard>().Instance.Proposal;
            Assert.Equal(proposal.Id, open.PreviewId);
            Assert.Equal(AgentStoredProposalStatus.Pending, open.Status);
            AssertTypedReason(page, actions);
        }
    }

    /// <summary>Keeps the displayed run and its feed when a status reload fails.</summary>
    [Fact]
    public async Task ReloadStatus_Fails_KeepsTheRunAndLaterProposalsArrive()
    {
        using var run = CreateRun(withGoal: true);
        var page = await RenderRunAsync(run);
        var revision = run.Apply(StoreApplicableProposal(run)).CurrentRevisionId;
        await CheckWithoutCliAsync(page);
        var invocations = _runner.Invocations.Count;
        var cache = Services.GetRequiredService<AgentRunReadCache>();
        var entries = (System.Collections.IDictionary)typeof(AgentRunReadCache).GetField("_entries", PageMembers)!.GetValue(cache)!;
        entries.Remove((run.RunGuid, AgentRunService.StatusKind));
        Assert.False(cache.TryGet<AgentRunStatus>(run.RunGuid, AgentRunService.StatusKind, out _, out _));
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 1));

        await ReloadButton(page).ClickAsync(new MouseEventArgs());

        Assert.Equal("status", Assert.Single(_runner.Invocations.Skip(invocations)).ExpectedCommand);
        Assert.Equal(revision.ToString(), Snapshot(page)!.CurrentRevisionId);
        Assert.Equal(0, ProposalsUsed(page));
        Assert.NotNull(page.FindComponent<AgentCliFailureNotice>().Instance.Failure);
        AssertRunChangedNotice(page);

        var arrival = run.Preview(adds: [Card(Third)], removes: [Card(Second)]);
        await CheckWithoutCliAsync(page);

        Assert.Contains(Snapshot(page)!.Proposals, proposal => proposal.PreviewId == arrival.Id);
        AssertRunChangedNotice(page);
    }

    /// <summary>Drops a reload's publication after the owner opens Setup.</summary>
    [Fact]
    public async Task ReloadStatus_SetupOpenedDuringTheCall_PublishesNothing()
    {
        using var run = CreateRun(withGoal: true);
        var page = await RenderRunAsync(run);
        run.Apply(StoreApplicableProposal(run));
        await CheckWithoutCliAsync(page);
        var oldSnapshot = Snapshot(page);
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(status.Task);
        var invocations = _runner.Invocations.Count;
        var click = ReloadButton(page).ClickAsync(new MouseEventArgs());
        try
        {
            await page.InvokeAsync(() =>
            {
                Assert.True(ReloadButton(page).HasAttribute("disabled"));
                SetRunId(page, null);
                typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
            });
        }
        finally
        {
            status.TrySetResult(Status(run));
            await click;
        }

        Assert.Equal("status", Assert.Single(_runner.Invocations.Skip(invocations)).ExpectedCommand);
        Assert.Same(oldSnapshot, Snapshot(page));
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Shows the latest check time after the first timer tick.</summary>
    [Fact]
    public async Task FeedStatus_AfterCheck_ShowsLastCheckedTime()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        Assert.Equal("Not checked yet.", FeedCheckText(page));

        await TickAsync(page);

        await page.InvokeAsync(() => Assert.Equal("Last checked 00:00.", FeedCheckText(page)));
    }

    /// <summary>Shows when the check started even if it finished in the next minute.</summary>
    [Fact]
    public async Task FeedStatus_CheckFinishesInLaterMinute_ShowsStartTime()
    {
        _clock.Advance(TimeSpan.FromSeconds(58));
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        using var hold = HoldRead(offset: 1);
        var check = Poller(page).CheckNowAsync();
        try
        {
            await hold.Entered.Task;
            await page.InvokeAsync(() => _clock.Advance(TimeSpan.FromSeconds(2)));
        }
        finally
        {
            hold.Dispose();
        }

        await check;
        await page.InvokeAsync(() => Assert.Equal("Last checked 00:00.", FeedCheckText(page)));
    }

    /// <summary>Formats the check time in the injected clock's local zone.</summary>
    [Fact]
    public async Task FeedStatus_OtherTimeZone_ShowsLocalTime()
    {
        _clock.Zone = TimeZoneInfo.CreateCustomTimeZone("Test zone", TimeSpan.FromHours(3), "Test zone", "Test zone");
        using var run = CreateRun();
        var page = await RenderRunAsync(run);

        await CheckWithoutCliAsync(page);

        await page.InvokeAsync(() => Assert.Equal("Last checked 03:00.", FeedCheckText(page)));
    }

    /// <summary>Identifies the opening snapshot as the source when no check has succeeded.</summary>
    [Fact]
    public async Task FeedStatus_FirstCheckFails_SaysTheStateIsFromTheOpening()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        _beforeStateRead = (_, _) => throw new IOException("Run is unreadable.");

        await CheckWithoutCliAsync(page);

        await page.InvokeAsync(() =>
        {
            Assert.Equal("Last checked 00:00.", FeedCheckText(page));
            Assert.Equal("Studio cannot read the run. Showing the state from when the page opened it.", FeedFailureText(page));
        });
    }

    /// <summary>Shows the same status and Refresh control across the main views.</summary>
    [Fact]
    public async Task FeedStatus_RunWithoutProposals_IsShownInChat()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        await CheckWithoutCliAsync(page);
        Assert.Equal("Chat", page.Find("#workbench-stage-heading").TextContent);
        AssertFeedControls();

        await page.InvokeAsync(() => ProposalButton(page).ClickAsync(new MouseEventArgs()));
        Assert.Equal("Proposal review", page.Find("#workbench-stage-heading").TextContent);
        AssertFeedControls();

        await DockButton(page, "History").ClickAsync(new MouseEventArgs());
        Assert.Equal("History", page.Find("#workbench-stage-heading").TextContent);
        AssertFeedControls();

        void AssertFeedControls()
        {
            Assert.Equal("Last checked 00:00.", FeedCheckText(page));
            Assert.Equal("Refresh proposals", page.Find(".run-feed-status button").TextContent);
        }
    }

    /// <summary>Clears the prior time before the new run's cursor read completes.</summary>
    [Fact]
    public async Task FeedStatus_OtherRunOpened_ShowsNoTimeOfTheFirstRun()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var page = await RenderRunAsync(run);
        await CheckWithoutCliAsync(page);
        await page.InvokeAsync(() => Assert.Equal("Last checked 00:00.", FeedCheckText(page)));
        var held = JSInterop.Setup<string?>("sessionStorage.getItem", FeedKey(other));
        _runner.Enqueue(Status(other));

        try
        {
            await OpenAsync(page, other);

            Assert.Single(held.Invocations);
            Assert.Equal(other.RunId, Snapshot(page)!.Run.RunId);
            Assert.Equal("Not checked yet.", FeedCheckText(page));
        }
        finally
        {
            await page.InvokeAsync(() => held.SetResult(null));
        }
    }

    /// <summary>Resumes the feed from the browser callback without waiting for a timer.</summary>
    [Fact]
    public async Task TabHidden_ThenVisible_ChecksAtOnce()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var reads = _stateReads;
        var calls = _runner.Invocations.Count;

        await page.InvokeAsync(() => page.Instance.OnTabVisibilityChanged(true));
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + TimeSpan.FromSeconds(30)));
        Assert.Equal(reads, _stateReads);

        await page.InvokeAsync(() => page.Instance.OnTabVisibilityChanged(false));
        await _clock.WaitForTimerAsync(Interval, count: 2);

        Assert.True(_stateReads > reads);
        Assert.Equal(calls, _runner.Invocations.Count);
    }

    /// <summary>Checks the public instance method and argument used by the browser.</summary>
    [Fact]
    public void OnTabVisibilityChanged_CanBeCalledByTheScript()
    {
        var method = Assert.Single(typeof(AgentWorkbench).GetMethods(BindingFlags.Public | BindingFlags.Instance),
            method => method.GetCustomAttributes<JSInvokableAttribute>()
                .Any(attribute => (attribute.Identifier ?? method.Name) == "OnTabVisibilityChanged"));

        Assert.Equal(typeof(bool), Assert.Single(method.GetParameters()).ParameterType);
    }

    /// <summary>Continues checking if the optional browser script cannot be called.</summary>
    [Fact]
    public async Task VisibilityScriptUnavailable_ActiveRun_KeepsThreeSeconds()
    {
        JSInterop.SetupVoid("studioVisibility.watch", _ => true)
            .SetException(new JSException("Visibility script unavailable."));
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var reads = _stateReads;

        await TickAsync(page);

        Assert.True(_stateReads > reads);
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Unregisters with the page's ID and gives the replacement its own ID.</summary>
    [Fact]
    public async Task Dispose_AfterWatch_CallsUnwatchAndReleasesTheReference()
    {
        using var run = CreateRun();
        await RenderRunAsync(run);
        var watch = Assert.Single(JSInterop.Invocations["studioVisibility.watch"]);
        var id = Assert.IsType<string>(watch.Arguments[0]);
        var reference = Assert.IsType<DotNetObjectReference<AgentWorkbench>>(watch.Arguments[1]);

        await this.DisposeComponentsOnDispatcherAsync();

        var unwatch = Assert.Single(JSInterop.Invocations["studioVisibility.unwatch"]);
        Assert.Equal(id, Assert.IsType<string>(Assert.Single(unwatch.Arguments)));
        Assert.Throws<ObjectDisposedException>(() => { _ = reference.Value; });

        _runner.Enqueue(Status(run));
        RenderRun(run);
        var watches = JSInterop.Invocations["studioVisibility.watch"];
        Assert.Equal(2, watches.Count);
        Assert.NotEqual(id, Assert.IsType<string>(watches[1].Arguments[0]));
    }

    /// <summary>Releases the .NET reference even if the browser rejects unregistering.</summary>
    [Fact]
    public async Task Dispose_UnwatchFails_StillReleasesTheReference()
    {
        JSInterop.SetupVoid("studioVisibility.unwatch", _ => true)
            .SetException(new JSDisconnectedException("Browser disconnected."));
        using var run = CreateRun();
        await RenderRunAsync(run);
        var watch = Assert.Single(JSInterop.Invocations["studioVisibility.watch"]);
        var reference = Assert.IsType<DotNetObjectReference<AgentWorkbench>>(watch.Arguments[1]);

        await this.DisposeComponentsOnDispatcherAsync();

        Assert.Single(JSInterop.Invocations["studioVisibility.unwatch"]);
        Assert.Throws<ObjectDisposedException>(() => { _ = reference.Value; });
    }

    /// <summary>Starts a store read before the first timer would fire.</summary>
    [Fact]
    public async Task Refresh_Clicked_ChecksAtOnce()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var now = _clock.GetUtcNow();
        var reads = _stateReads;

        await RefreshAsync(page);

        Assert.True(_stateReads > reads);
        Assert.Equal(now, _clock.GetUtcNow());
        Assert.Equal("Last checked 00:00.", FeedCheckText(page));
    }

    /// <summary>Shows a revision committed elsewhere using the store alone.</summary>
    [Fact]
    public async Task Refresh_ClickedAfterTheRunChangedElsewhere_StartsNoCliCall()
    {
        using var run = CreateRun(withGoal: true);
        var page = await RenderRunAsync(run);
        var calls = _runner.Invocations.Count;
        var revision = run.Apply(StoreApplicableProposal(run)).CurrentRevisionId;

        await RefreshAsync(page);

        Assert.Equal(revision.ToString(), Snapshot(page)!.CurrentRevisionId);
        Assert.Contains($"Revision {revision.ToString("N")[..8]}", page.Find(".run-meta").TextContent);
        Assert.Equal(calls, _runner.Invocations.Count);
    }

    /// <summary>Retains the last confirmed proposals during an unreadable check and clears the notice on recovery.</summary>
    [Fact]
    public async Task UnreadableRun_KeepsLastProposalsAndSaysSinceWhen()
    {
        using var run = CreateRun();
        var known = StoreProposal(run);
        var page = await RenderRunAsync(run);
        await CheckWithoutCliAsync(page);
        _beforeStateRead = (_, _) => throw new IOException("Run is unreadable.");

        await page.InvokeAsync(() => _clock.Advance(TimeSpan.FromMinutes(1)));
        await _clock.WaitForTimerAsync(Interval, count: 3);
        await page.InvokeAsync(() => AssertStaleProposal(page, known.Id));

        _beforeStateRead = null;
        await TickAsync(page, count: 4);

        await page.InvokeAsync(() =>
        {
            Assert.Null(FeedFailureText(page));
            Assert.Equal(known.Id, Assert.Single(Snapshot(page)!.Proposals).PreviewId);
        });
    }

    /// <summary>Retries an unconfirmed proposal read without waiting for a new store write.</summary>
    [Fact]
    public async Task ProposalReadFails_SaysSinceWhenAndRecoversWithoutAStoreWrite()
    {
        using var run = CreateRun();
        var known = StoreProposal(run);
        var page = await RenderRunAsync(run);
        await CheckWithoutCliAsync(page);
        var arrival = StoreProposal(run, Third);
        // The producer and the revision check each read the state before the proposal read.
        var failedRead = _stateReads + 3;
        _beforeStateRead = (_, read) =>
        {
            if (read == failedRead)
            {
                throw new IOException("Proposals are unreadable.");
            }
        };

        await page.InvokeAsync(() => _clock.Advance(TimeSpan.FromMinutes(1)));
        await _clock.WaitForTimerAsync(Interval, count: 3);
        await page.InvokeAsync(() => AssertStaleProposal(page, known.Id));

        await TickAsync(page, count: 4);

        await page.InvokeAsync(() =>
        {
            Assert.Contains(Snapshot(page)!.Proposals, proposal => proposal.PreviewId == arrival.Id);
            Assert.Null(FeedFailureText(page));
        });
    }

    /// <summary>Updates the status child on a timer tick without rendering the header again.</summary>
    [Fact]
    public async Task FeedStatus_CheckWithoutNews_DoesNotRenderThePage()
    {
        ComponentFactories.AddStub<RunHeader>();
        _clock.Advance(TimeSpan.FromSeconds(58));
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        await CheckWithoutCliAsync(page);
        await page.InvokeAsync(() => Assert.Equal("Last checked 00:00.", FeedCheckText(page)));
        await page.InvokeAsync(() =>
        {
            // Isolate the feed from the independent deadline display timer.
            typeof(AgentWorkbench).GetMethod("StopDeadlineTimer", PageMembers)!.Invoke(page.Instance, null);
        });
        var header = page.FindComponent<Stub<RunHeader>>();
        var before = header.RenderCount;

        await TickAsync(page, count: 3);

        await page.InvokeAsync(() =>
        {
            Assert.Equal("Last checked 00:01.", FeedCheckText(page));
            Assert.Equal(before, header.RenderCount);
        });
    }

    /// <summary>Suppresses the status child's render when a check finishes after disposal.</summary>
    [Fact]
    public async Task FeedStatus_CheckEndsAfterDispose_DoesNotRender()
    {
        using var run = CreateRun();
        var page = await RenderRunAsync(run);
        var status = page.FindComponent<RunFeedStatus>();
        using var hold = HoldRead(offset: 1);
        var check = Poller(page).CheckNowAsync();
        var renders = status.RenderCount;
        try
        {
            await hold.Entered.Task;
            await this.DisposeComponentsOnDispatcherAsync();
        }
        finally
        {
            hold.Dispose();
        }

        await check;
        Assert.Equal(renders, status.RenderCount);
    }

    /// <summary>Hides the status for a preview, including after leaving a checked run.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FeedStatus_PreviewRun_IsNotShown(bool afterConnectedRun)
    {
        using var run = CreateRun();
        ConfigureRunServices(run);
        IRenderedComponent<AgentWorkbench> page;
        if (afterConnectedRun)
        {
            var disconnected = false;
            Services.AddScoped<IAgentRunService>(provider =>
                new DisconnectableRunService(ActivatorUtilities.CreateInstance<AgentRunService>(provider), () => disconnected));
            _runner.Enqueue(Status(run));
            page = RenderRun(run);
            await _clock.WaitForTimerAsync(Interval);
            await CheckWithoutCliAsync(page);
            await page.InvokeAsync(() =>
            {
                Assert.Equal("Last checked 00:00.", FeedCheckText(page));
                disconnected = true;
            });
            await OpenAsync(page, "sample-tune");
        }
        else
        {
            Services.AddScoped<IAgentRunService, NotConnectedAgentRunService>();
            Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-tune");
            page = Render<AgentWorkbench>();
        }

        page.WaitForAssertion(() =>
        {
            Assert.True(Snapshot(page) is { IsPreview: true });
            Assert.Empty(page.FindAll(".run-feed-status"));
            Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Refresh proposals");
        });
        Assert.Equal(afterConnectedRun ? 1 : 0, _runner.Invocations.Count);
    }

    private sealed class DisconnectableRunService(IAgentRunService connected, Func<bool> disconnected) : IAgentRunService
    {
        private readonly NotConnectedAgentRunService _preview = new();

        private IAgentRunService Current => disconnected() ? _preview : connected;

        /// <inheritdoc />
        public Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(AgentDraftRunSpecRequest request,
            CancellationToken cancellationToken) => Current.DraftRunSpecAsync(request, cancellationToken);

        /// <inheritdoc />
        public Task<AgentRunInitializationResult> InitializeAsync(AgentInitializeRunRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            Current.InitializeAsync(request, context, cancellationToken);

        /// <inheritdoc />
        public Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken) =>
            Current.GetStatusAsync(runId, cancellationToken);

        /// <inheritdoc />
        public Task<AgentWorkbenchResult<IReadOnlyList<DeckFlow.Core.Agent.Workbench.AgentRunSummary>>> ListRunsAsync(AgentRunListFilter filter,
            CancellationToken cancellationToken) => Current.ListRunsAsync(filter, cancellationToken);

        /// <inheritdoc />
        public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(
            Guid runId, CancellationToken cancellationToken) => Current.GetRevisionHistoryAsync(runId, cancellationToken);

        /// <inheritdoc />
        public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(Guid runId, Guid revisionId,
            CancellationToken cancellationToken) => Current.GetRevisionAsync(runId, revisionId, cancellationToken);

        /// <inheritdoc />
        public Task<AgentWorkbenchResult<AgentRunOutcome>> GetOutcomeAsync(Guid runId, CancellationToken cancellationToken) =>
            Current.GetOutcomeAsync(runId, cancellationToken);
    }

    private static string FeedCheckText(IRenderedComponent<AgentWorkbench> page) =>
        page.Find(".run-feed-status span").TextContent;

    private static string? FeedFailureText(IRenderedComponent<AgentWorkbench> page) =>
        page.FindAll(".run-feed-status [role=status]").SingleOrDefault()?.TextContent.Trim();

    private static Task RefreshAsync(IRenderedComponent<AgentWorkbench> page) =>
        page.Find(".run-feed-status button").ClickAsync(new MouseEventArgs());

    private static void AssertStaleProposal(IRenderedComponent<AgentWorkbench> page, string previewId)
    {
        Assert.Equal(previewId, Assert.Single(Snapshot(page)!.Proposals).PreviewId);
        Assert.Equal("Last checked 00:01.", FeedCheckText(page));
        Assert.Equal("Studio cannot read the run. Showing the state from 00:00.", FeedFailureText(page));
    }

    private async Task CheckWithoutCliAsync(IRenderedComponent<AgentWorkbench> page)
    {
        var invocations = _runner.Invocations.Count;
        await Poller(page).CheckNowAsync();
        Assert.Equal(invocations, _runner.Invocations.Count);
    }

    private static AngleSharp.Dom.IElement DockButton(IRenderedComponent<AgentWorkbench> page, string name) =>
        page.FindAll(".stage-dock button").Single(button => button.TextContent.Trim() == name);

    private static AngleSharp.Dom.IElement ReloadButton(IRenderedComponent<AgentWorkbench> page) =>
        page.Find("#workbench-run-changed button");

    private static void AssertRunChangedNotice(IRenderedComponent<AgentWorkbench> page)
    {
        var notice = page.Find("#workbench-run-changed");
        Assert.Equal("This run changed outside this page. Budget, time, unmet requirements and the other status values are from before that change.",
            notice.QuerySelector("[role='status']")!.TextContent);
        Assert.Equal("Load the run status", ReloadButton(page).TextContent.Trim());
        Assert.Equal("status", notice.PreviousElementSibling?.GetAttribute("role"));
    }

    private static int ProposalsUsed(IRenderedComponent<AgentWorkbench> page) =>
        Assert.Single(Snapshot(page)!.Budget, counter => counter.Label == "Proposals").Used;

    private static async Task<ProposalActions> TypeReasonAsync(IRenderedComponent<AgentWorkbench> page)
    {
        var actions = page.FindComponent<ProposalActions>().Instance;
        await page.Find(".decision-reject").ClickAsync(new MouseEventArgs());
        page.Find("input[maxlength='2048']").Input("Keep this rejection reason.");
        return actions;
    }

    private static void AssertTypedReason(IRenderedComponent<AgentWorkbench> page, ProposalActions actions)
    {
        Assert.Same(actions, page.FindComponent<ProposalActions>().Instance);
        Assert.Equal("Keep this rejection reason.", page.Find("input[maxlength='2048']").GetAttribute("value"));
    }

    private static AgentRunFeedCursor SeedCursor(AgentRunReaderFixture run, AgentRunFeedLedger ledger)
    {
        Assert.Equal(AgentRunReadStatus.Ok, new AgentRunFeedProducer(run.CreateReader(), ledger).Check(run.RunGuid).Status);
        var page = ledger.Read(run.RunGuid, null);
        return new AgentRunFeedCursor { Epoch = page.Epoch, Sequence = page.LatestSequence };
    }

    private static string FeedKey(AgentRunReaderFixture run) => $"deckflow-studio-run-feed:{run.RunId}";

    private IEnumerable<JSRuntimeInvocation> FeedWrites(AgentRunReaderFixture run) =>
        JSInterop.Invocations["sessionStorage.setItem"].Where(invocation => Equals(invocation.Arguments[0], FeedKey(run)));

    private int FeedReads(AgentRunReaderFixture run) =>
        JSInterop.Invocations["sessionStorage.getItem"].Count(invocation => Equals(invocation.Arguments[0], FeedKey(run)));

    private void AssertFeedRead(AgentRunReaderFixture run) => Assert.Equal(1, FeedReads(run));

    private static AngleSharp.Dom.IElement Entry(IRenderedComponent<AgentWorkbench> page, string id) =>
        Assert.Single(page.FindAll(".proposal-entry"), entry => entry.GetAttribute("data-preview-id") == id);

    private static void AssertMarked(IRenderedComponent<AgentWorkbench> page, string id)
    {
        Assert.Single(page.FindAll(".proposal-entry .badge"));
        Assert.Equal("New", Entry(page, id).QuerySelector(".badge")?.TextContent);
        Assert.Equal("New", ProposalButton(page).QuerySelector(".badge")?.TextContent);
    }

    private static void AssertNoMarkers(IRenderedComponent<AgentWorkbench> page)
    {
        Assert.Empty(page.FindAll(".proposal-entry .badge"));
        Assert.Null(ProposalButton(page).QuerySelector(".badge"));
    }

    private static string? NewProposalNotice(IRenderedComponent<AgentWorkbench> page) =>
        page.FindAll("[aria-live='polite']").Select(element => element.TextContent)
            .SingleOrDefault(text => text.EndsWith(" new proposal.", StringComparison.Ordinal)
                || text.EndsWith(" new proposals.", StringComparison.Ordinal));

    private AgentRunReaderFixture CreateRun(string? root = null, Guid? runId = null, bool withGoal = false) =>
        new(Deck(100, Card(First)), AgentMode.Tune,
            goals: withGoal ? [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }] : null,
            startTime: _clock.GetUtcNow(), root: root, runId: runId ?? Guid.NewGuid());

    private static AgentRevisionPreview StoreProposal(AgentRunReaderFixture run, Guid? added = null) =>
        run.Preview(adds: [Card(added ?? Second)], removes: [Card(First)]);

    private AgentRevisionPreview StoreApplicableProposal(AgentRunReaderFixture run, Guid? added = null) =>
        run.Evaluate(StoreProposal(run, added), 40, 60, observedAt: _clock.GetUtcNow());

    private async Task<IRenderedComponent<AgentWorkbench>> RenderRunAsync(AgentRunReaderFixture run,
        IAgentProposalService? proposalService = null, AgentRunFeedLedger? ledger = null)
    {
        ConfigureRunServices(run, proposalService, ledger);
        _runner.Enqueue(Status(run));
        var page = RenderRun(run);
        await _clock.WaitForTimerAsync(Interval);
        await RenderCurrentStateAsync(page);
        return page;
    }

    private void ConfigureRunServices(AgentRunReaderFixture run,
        IAgentProposalService? proposalService = null, AgentRunFeedLedger? ledger = null)
    {
        Services.AddStoreBackedAgentWorkbench(run.Root);
        if (ledger is not null)
        {
            Services.AddSingleton(ledger);
        }

        if (proposalService is not null)
        {
            Services.AddSingleton<IAgentProposalService>(proposalService);
        }

        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IAgentCliRunner>(_runner);
        Services.AddScoped<NavRailState>();
        Services.AddSingleton(provider => new AgentRunStoreReader(run.Root,
            provider.GetRequiredService<IAgentRunRootProbe>(), _clock, ReadBytes, retryCount: 0));
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
    }

    private IRenderedComponent<AgentWorkbench> RenderRun(AgentRunReaderFixture run)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        return Render<AgentWorkbench>();
    }

    private Task OpenAsync(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run) =>
        OpenAsync(page, run.RunId);

    private async Task OpenAsync(IRenderedComponent<AgentWorkbench> page, string runId)
    {
        var load = await BeginOpenAsync(page, runId);
        await load;
        await RenderCurrentStateAsync(page);
    }

    private static Task<Task> BeginOpenAsync(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run) =>
        BeginOpenAsync(page, run.RunId);

    private static async Task<Task> BeginOpenAsync(IRenderedComponent<AgentWorkbench> page, string runId)
    {
        Task load = Task.CompletedTask;
        await page.InvokeAsync(() =>
        {
            SetRunId(page, runId);
            load = (Task)typeof(AgentWorkbench).GetMethod("LoadAsync", PageMembers)!.Invoke(page.Instance, [true])!;
        });
        return load;
    }

    private static Task RenderCurrentStateAsync(IRenderedComponent<AgentWorkbench> page) =>
        page.InvokeAsync(() =>
        {
            typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(page.Instance, null);
            typeof(AgentWorkbench).GetMethod("StateHasChanged", PageMembers)!.Invoke(page.Instance, null);
        });

    private static void SetRunId(IRenderedComponent<AgentWorkbench> page, string? runId) =>
        typeof(AgentWorkbench).GetProperty(nameof(AgentWorkbench.RunId))!.SetValue(page.Instance, runId);

    private static AgentCliRunResult Status(AgentRunReaderFixture run)
    {
        var reply = JsonNode.Parse(StatusReply(run.RunGuid, run.State.CurrentRevisionId))!;
        reply["status"]!["state"] = "Active";
        var proposed = run.State.RevisionPreviews.Count;
        var budget = reply["status"]!["budget"]!;
        budget["limits"]!["proposals"] = 12;
        budget["used"]!["proposals"] = proposed;
        budget["remaining"]!["proposals"] = 12 - proposed;
        reply["status"]!["deadline"] = run.State.RunSpec.Authorization.Budget.Deadline.ToString("O");
        return CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString());
    }

    private async Task TickAsync(IRenderedComponent<AgentWorkbench> page, int count = 2)
    {
        await page.InvokeAsync(() => _clock.Advance(Interval));
        await _clock.WaitForTimerAsync(Interval, count);
    }

    private byte[] ReadBytes(string path)
    {
        if (Path.GetFileName(path) == "state.json")
        {
            var read = Interlocked.Increment(ref _stateReads);
            _beforeStateRead?.Invoke(path, read);
        }

        return AgentRunStore.ReadSharedBytes(path);
    }

    private HeldRead HoldRead(int offset)
    {
        var target = _stateReads + offset;
        return HoldReadUntil(read => read == target);
    }

    private HeldRead HoldReadUntil(Func<int, bool> matches)
    {
        var hold = new HeldRead();
        _beforeStateRead = (_, read) =>
        {
            if (matches(read) && hold.Entered.TrySetResult())
            {
                hold.Release.Task.GetAwaiter().GetResult();
            }
        };
        return hold;
    }

    private static T Field<T>(IRenderedComponent<AgentWorkbench> page, string name) =>
        Field<T>(page.Instance, name);

    private static T Field<T>(AgentWorkbench instance, string name) =>
        (T)typeof(AgentWorkbench).GetField(name, PageMembers)!.GetValue(instance)!;

    private static AgentWorkbenchSnapshot? Snapshot(IRenderedComponent<AgentWorkbench> page) => Field<AgentWorkbenchSnapshot?>(page, "_snapshot");

    private static AgentRunFeedPoller Poller(IRenderedComponent<AgentWorkbench> page) => Field<AgentRunFeedPoller>(page, "_feedPoller");

    private static AngleSharp.Dom.IElement ProposalButton(IRenderedComponent<AgentWorkbench> page) =>
        page.FindAll(".stage-dock button").Single(button => button.TextContent.TrimStart().StartsWith("Proposal (", StringComparison.Ordinal));

    private static string Stage(IRenderedComponent<AgentWorkbench> page) => page.Find("#workbench-stage").TextContent;

    private sealed class HeldRead : IDisposable
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Dispose() => Release.TrySetResult();
    }
}
