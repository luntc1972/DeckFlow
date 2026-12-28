using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.Tests.Services.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using LibraryRun = DeckFlow.Studio.Models.Agent.AgentRunSummary;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises setup and read notifications through the Workbench UI.</summary>
public sealed class AgentWorkbenchSetupPanelTests : BunitContext
{
    private const string Root = @"C:\fake-runs";
    private static readonly DateTimeOffset ReadAt = AgentRunServiceTests.RunStartedAt;
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Registers standard Studio page services.</summary>
    public AgentWorkbenchSetupPanelTests()
    {
        JSInterop.SetupWorkbenchJs();
        Services.AddScoped<NavRailState>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());
        Services.AddSingleton<TimeProvider>(RunClock);
    }

    /// <summary>Gates the Workbench and explains both CLI location sources.</summary>
    [Theory]
    [InlineData(AgentCliPathSource.Default, "default location next to Studio")]
    [InlineData(AgentCliPathSource.Override, "AgentWorkbench:CliPath setting")]
    public void AgentWorkbench_SetupNotReady_ShowsOnlySetupPanel(AgentCliPathSource source, string sourceText)
    {
        ArrangePreview(new(FakeAgentSetupCheck.NotReady(Root, source)));
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        Navigate(run.RunId);

        var page = Render<AgentWorkbench>();

        Assert.Equal("Agent Workbench", page.Find("h1").TextContent);
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "New run");
        Assert.DoesNotContain(page.FindAll("h2"), heading => heading.TextContent.Trim() == "Run library");
        Assert.Single(page.FindAll("button"));
        Assert.Empty(page.FindAll("#workbench-stage"));
        Assert.Equal(0, service.Count(run.RunId));
        Assert.Equal(0, service.ListCalls);
        var panel = page.FindComponent<AgentSetupPanel>();
        Assert.Contains(Root, panel.Markup);
        Assert.Contains("Detected volume: Not checked", panel.Markup);
        Assert.Contains(AgentSetupResult.SupportedTopology, panel.Find("section").TextContent);
        Assert.Contains(@"C:\DeckFlow\deckflow.exe", panel.Markup);
        Assert.Contains(sourceText, panel.Markup);
        Assert.Contains("Set MTG_DATA_DIR.", panel.Markup);
        Assert.Contains(AgentSetupResult.SetupGuide, panel.Find("section").TextContent);
        Assert.Equal("Re-check", panel.Find("button[type='button'].btn.btn-secondary").TextContent);
    }

    /// <summary>Checks setup when each page instance opens.</summary>
    [Fact]
    public void AgentWorkbench_EachPageOpen_RunsSetupCheckAgain()
    {
        var setup = new FakeAgentSetupCheck(FakeAgentSetupCheck.Ready(Root));
        ArrangePreview(setup);
        Assert.Equal(0, setup.Calls);

        Render<AgentWorkbench>();
        Assert.Equal(1, setup.Calls);
        Render<AgentWorkbench>();
        Assert.Equal(2, setup.Calls);
    }

    /// <summary>Shows two root causes with one shared action and explains when Studio must restart.</summary>
    [Fact]
    public void AgentSetupPanel_MultipleRunRootProblems_ShowsSharedInstructionOnce()
    {
        var result = FakeAgentSetupCheck.Ready(Root) with
        {
            Problems =
            [
                AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootInvalid, "The MTG_DATA_DIR path is a file."),
                AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.UnsupportedVolume, "The MTG_DATA_DIR path is not on a local NTFS drive.")
            ]
        };

        var panel = Render<AgentSetupPanel>(parameters => parameters.Add(p => p.Result, result));

        Assert.Collection(panel.FindAll("li"),
            item => Assert.Equal("The MTG_DATA_DIR path is a file.", item.TextContent),
            item => Assert.Equal("The MTG_DATA_DIR path is not on a local NTFS drive.", item.TextContent));
        Assert.Single(panel.FindAll("p"), p => p.TextContent.Contains(@"%LOCALAPPDATA%\DeckFlow", StringComparison.Ordinal));
        Assert.Contains("Restart Studio", panel.Markup);
        Assert.Contains("process environment", panel.Markup);
        Assert.DoesNotContain(Root, panel.Find("ul").TextContent);
    }

    /// <summary>Explains the required restart for a linked run root.</summary>
    [Fact]
    public void AgentSetupPanel_RunRootLinkedAlone_ShowsRestartInstruction()
    {
        var result = FakeAgentSetupCheck.Ready(Root) with
        {
            Problems = [AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootLinked, "The run root is linked.")]
        };

        var panel = Render<AgentSetupPanel>(parameters => parameters.Add(p => p.Result, result));

        Assert.Contains("Restart Studio", panel.Markup);
    }

    /// <summary>Loads the library on the existing page after setup is fixed.</summary>
    [Fact]
    public void AgentWorkbench_RecheckAfterFix_LoadsLibraryWithoutReload()
    {
        var setup = new FakeAgentSetupCheck(FakeAgentSetupCheck.NotReady(Root), FakeAgentSetupCheck.Ready(Root));
        ArrangePreview(setup);
        var page = Render<AgentWorkbench>();

        page.Find("button.btn-secondary").Click();

        page.WaitForAssertion(() => Assert.Equal("Sample Tune run",
            page.Find(".run-library a[href='agent-workbench?run=sample-tune']").TextContent));
        Assert.Empty(page.FindComponents<AgentSetupPanel>());
        Assert.Equal(2, setup.Calls);
    }

    /// <summary>Shows the configured root in both views.</summary>
    [Fact]
    public void AgentWorkbench_SetupReady_ShowsRootInLibraryAndRun()
    {
        Services.AddPreviewAgentWorkbench();
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        AssertRoot(page, Root);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-tune");
        page.WaitForAssertion(() => Assert.Equal("Sample Tune run", page.Find("h1").TextContent));
        AssertRoot(page, Root);
    }

    /// <summary>Returns to the library when status fails and only a different read is stale.</summary>
    [Fact]
    public async Task AgentWorkbench_StatusFailsWithOnlyHistoryStale_DropsRunView()
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        service.Reject(run.RunId, 2, Reject("Status failed."));
        Navigate(run.RunId);
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        Services.GetRequiredService<AgentWorkbenchReadStatus>().MarkStale(run.RunId, "history", ReadAt);

        using var command = Reserve(run.RunId);
        await page.InvokeAsync(command.Dispose).WaitAsync(TestTimeout);
        await page.Instance.CompletionRefresh.WaitAsync(TestTimeout);

        Assert.Null(Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId.ToString()));
    }

    /// <summary>Shows a failed listing and clears its alert after a successful listing.</summary>
    [Fact]
    public void AgentWorkbench_ListingFails_ShowsAlertUntilSuccessfulListing()
    {
        Services.AddPreviewAgentWorkbench();
        var service = ArrangeRuns();
        const string message = "Studio could not list the runs.";
        service.ListFailure = message;
        Services.GetRequiredService<AgentWorkbenchReadStatus>().SetSkipped(2);

        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        Assert.Equal(message, page.Find("[role='alert']").TextContent.Trim());
        Assert.DoesNotContain("No runs found.", page.Markup);
        Assert.DoesNotContain("were skipped", page.Markup);
        Assert.Contains(page.FindAll("button"), button => button.TextContent.Trim() == "New run");

        service.ListFailure = null;
        var retry = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(retry);
        Assert.Empty(retry.FindAll("[role='alert']"));
        Assert.Contains("No runs found.", retry.Markup);
    }

    /// <summary>Shows each failed revision read once, keeps the deck, and scopes the alert to the loaded run.</summary>
    [Theory]
    [InlineData("History failed.")]
    [InlineData("Detail failed.")]
    public void AgentWorkbench_RevisionReadsFail_ShowsDistinctAlertsAndKeepsRun(string detailFailure)
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var other = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run, other);
        const string historyFailure = "History failed.";
        service.StatusDeck = [new() { CardId = Guid.NewGuid(), Name = "Island", Quantity = 3, Zone = AgentZone.MainDeck }];
        service.HistoryFailure = (run.RunId, historyFailure);
        service.DetailFailure = (run.RunId, detailFailure);
        Navigate(run.RunId);

        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        Assert.Equal("Run " + run.RunId.ToString("N")[..8], page.Find("h1").TextContent);
        Assert.Contains("Island", page.Find("#workbench-deck").TextContent);
        Assert.Equal(new[] { historyFailure, detailFailure }.Distinct(),
            page.FindAll("[role='alert']").Select(alert => alert.TextContent.Trim()));
        AgentWorkbenchPageTests.ClickAndWait(page.FindAll("button").Single(button => button.TextContent.Trim() == "History"));
        Assert.DoesNotContain("No revisions to display.", page.Markup);

        Navigate(other.RunId);
        page.WaitForAssertion(() => Assert.Equal("Run " + other.RunId.ToString("N")[..8], page.Find("h1").TextContent));
        Assert.Empty(page.FindAll("[role='alert']"));

        service.HistoryFailure = null;
        service.DetailFailure = null;
        Navigate(run.RunId);
        page.WaitForAssertion(() => Assert.Equal("Run " + run.RunId.ToString("N")[..8], page.Find("h1").TextContent));
        Assert.Empty(page.FindAll("[role='alert']"));
    }

    /// <summary>Retains the newer revision failure when a previous read of the same run finishes first.</summary>
    [Fact]
    public async Task LoadAsync_EarlierRevisionReadFailsFirst_KeepsNewerRevisionFailure()
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var key = run.RunId.ToString();
        var gate = new StatusGate();
        service.HistoryGate = gate;
        service.HistoryFailure = (run.RunId, "Earlier history failure.");

        var earlier = coordinator.LoadAsync(key);
        await gate.Entered.Task.WaitAsync(TestTimeout);
        var later = coordinator.LoadAsync(key);
        Assert.Equal(1, service.Count(run.RunId));
        service.HistoryGate = null;
        service.HistoryFailure = (run.RunId, "Newer history failure.");

        gate.Release.SetResult();
        Assert.All(await Task.WhenAll(earlier, later).WaitAsync(TestTimeout), snapshot => Assert.NotNull(snapshot));
        Assert.Equal("Newer history failure.", coordinator.GetRevisionFailures(key).History);
    }

    /// <summary>Keeps the history alert when reopening a cached run after a status timeout.</summary>
    [Fact]
    public void AgentWorkbench_ReopenAfterUnreadableHistoryAndStatusTimeout_KeepsHistoryAlert()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var (runner, runId, status) = ArrangeStoredRun(root, unreadableHistory: true);
            runner.Enqueue(status);
            runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
            Navigate(runId);
            var page = Render<AgentWorkbench>();
            AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
            page.Find("button.run-library-link").Click();
            page.WaitForAssertion(() => Assert.NotNull(page.Find("#run-library-heading")));

            Navigate(runId);
            page.WaitForAssertion(() => Assert.Contains("the latest read failed", page.Markup));
            AgentWorkbenchPageTests.ClickAndWait(page.FindAll("button").Single(button => button.TextContent.Trim() == "History"));

            AssertUnreadableHistory(page);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Keeps the history alert visible while finishing the run refreshes its status.</summary>
    [Fact]
    public async Task AgentWorkbench_FinishStatusReadInFlight_KeepsHistoryAlert()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var (runner, runId, status) = ArrangeStoredRun(root, unreadableHistory: true, connectFinish: true);
            var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            runner.Enqueue(status);
            runner.Enqueue(pending.Task.WaitAsync(TestTimeout));
            Navigate(runId);
            var page = Render<AgentWorkbench>();
            AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
            AgentWorkbenchPageTests.ClickAndWait(page.FindAll("button").Single(button => button.TextContent.Trim() == "History"));
            AssertUnreadableHistory(page);

            var finish = page.FindAll("button").Single(button => button.TextContent.Trim() == "Finish run");
            Assert.False(finish.HasAttribute("disabled"));
            var click = finish.ClickAsync(new MouseEventArgs());
            try
            {
                page.WaitForAssertion(() => Assert.True(
                    page.FindAll("button").Single(button => button.TextContent.Trim() == "Finish run").HasAttribute("disabled")));
                Assert.Equal(2, runner.Invocations.Count);
                AssertUnreadableHistory(page);
            }
            finally
            {
                pending.SetResult(status);
                await click.WaitAsync(TestTimeout);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Shows the deck and history alert from the last good read when reopening times out.</summary>
    [Fact]
    public async Task AgentWorkbench_ReopenWhileFinishReadPending_KeepsUpdatedDeckAndHistoryAlert()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var (runner, runId, status) = ArrangeStoredRun(root, unreadableHistory: true, connectFinish: true);
            var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            runner.Enqueue(status);
            runner.Enqueue(pending.Task);
            runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
            Navigate(runId);
            var page = Render<AgentWorkbench>();
            AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
            var click = page.InvokeAsync(() => page.FindAll("button")
                .Single(button => button.TextContent.Trim() == "Finish run").ClickAsync(new MouseEventArgs()));
            try
            {
                await page.InvokeAsync(() => Assert.Equal(2, runner.Invocations.Count)).WaitAsync(TestTimeout);
                await page.InvokeAsync(() => page.Find("button.run-library-link").ClickAsync(new MouseEventArgs()))
                    .WaitAsync(TestTimeout);
                Assert.NotNull(page.Find("#run-library-heading"));
                await page.InvokeAsync(() => Navigate(runId)).WaitAsync(TestTimeout);
                Assert.Equal(2, runner.Invocations.Count);
            }
            finally
            {
                pending.SetResult(WithCard(status, "New Card"));
                await click.WaitAsync(TestTimeout);
            }

            page.WaitForAssertion(() => Assert.Contains("the latest read failed", page.Markup), TestTimeout);
            // Why: A reopened active run renders twice; wait for the second render before reading the DOM.
            AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
            Assert.Equal(3, runner.Invocations.Count);
            Assert.Contains("New Card", page.Find("#workbench-deck").TextContent);
            Assert.Single(page.FindComponents<AgentCliFailureNotice>());
            AgentWorkbenchPageTests.ClickAndWait(page.FindAll("button").Single(button => button.TextContent.Trim() == "History"));
            AssertUnreadableHistory(page);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Keeps the deck from Finish run after it waits for a completion refresh.</summary>
    [Fact]
    public async Task AgentWorkbench_FinishWaitsForCompletionRefresh_KeepsNewerDeck()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var (runner, runId, status) = ArrangeStoredRun(root, unreadableHistory: false, connectFinish: true);
            var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            runner.Enqueue(status);
            runner.Enqueue(pending.Task.WaitAsync(TestTimeout));
            runner.Enqueue(WithCard(status, "New Card"));
            Navigate(runId);
            var page = Render<AgentWorkbench>();
            AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
            using var command = Reserve(runId);
            var click = Task.CompletedTask;
            try
            {
                await page.InvokeAsync(command.Dispose).WaitAsync(TestTimeout);
                Assert.Equal(2, runner.Invocations.Count);
                var finish = page.FindAll("button").Single(button => button.TextContent.Trim() == "Finish run");
                Assert.False(finish.HasAttribute("disabled"));
                click = finish.ClickAsync(new MouseEventArgs());
                await page.InvokeAsync(() => Assert.Equal(2, runner.Invocations.Count)).WaitAsync(TestTimeout);
            }
            finally
            {
                pending.SetResult(WithCard(status, "Old Card"));
                await Task.WhenAll(page.Instance.CompletionRefresh, click).WaitAsync(TestTimeout);
            }

            var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
            Assert.Equal("New Card", Assert.Single(coordinator.GetSnapshot(runId.ToString())!.Deck).Name);
            Assert.Contains("New Card", page.Find("#workbench-deck").TextContent);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Keeps the correlated status failure after loading the library.</summary>
    [Fact]
    public void AgentWorkbench_StatusFailsForUrlRun_ShowsFailureNoticeAfterLibraryLoad()
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        var failure = Reject("Studio could not read the run.");
        service.Reject(run.RunId, 1, failure);
        Navigate(run.RunId);

        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        Assert.Equal(1, service.ListCalls);
        Assert.Equal("Run library", page.Find("#run-library-heading").TextContent);
        var notice = page.FindComponent<AgentCliFailureNotice>();
        var alert = notice.Find("[role='alert']");
        Assert.Contains(failure.Sentence, alert.TextContent);
        Assert.Contains($"Error code: {failure.CliErrorCode}", alert.TextContent);
        Assert.Contains($"Correlation id: {failure.CorrelationId}", alert.TextContent);
        Assert.False(notice.Find("details").HasAttribute("open"));
        Assert.Equal("Technical details", notice.Find("summary").TextContent);
        Assert.Equal("Status", notice.Find("dt").TextContent);
        Assert.Equal("Read failed", notice.Find("dd").TextContent);
    }

    /// <summary>Renders untrusted failure text as text in each field.</summary>
    [Fact]
    public void AgentCliFailureNotice_ScriptText_EncodesSentenceAndDetails()
    {
        const string script = "<script>alert(1)</script>";
        var notice = Render<AgentCliFailureNotice>(parameters =>
            parameters.Add(p => p.Failure, new AgentCliFailure(script, "StateCorrupt", Guid.NewGuid(), [new(script, script)])));

        Assert.Empty(notice.FindAll("script"));
        Assert.Equal(script, notice.Find("p").TextContent);
        Assert.Equal(script, notice.Find("dt").TextContent);
        Assert.Equal(script, notice.Find("dd").TextContent);
    }

    /// <summary>Shows the skipped-folder message when there are omissions.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    public void RunLibrary_SkippedFolders_ShowsLineOnlyWhenNonzero(int count, bool shown)
    {
        var library = Render<RunLibrary>(parameters => parameters.Add(p => p.SkippedCount, count));

        Assert.Equal(shown, library.Markup.Contains("2 run folders could not be read and were skipped. The Studio log lists why.",
            StringComparison.Ordinal));
        if (!shown)
        {
            Assert.DoesNotContain("were skipped", library.Markup);
        }
    }

    /// <summary>Uses singular wording when one run folder is skipped.</summary>
    [Fact]
    public void RunLibrary_OneSkippedFolder_ShowsSingularMessage()
    {
        var library = Render<RunLibrary>(parameters => parameters.Add(p => p.SkippedCount, 1));

        Assert.Equal("1 run folder could not be read and was skipped. The Studio log lists why.",
            library.Find("p").TextContent);
    }

    /// <summary>Places the local stale read note after the run timestamp.</summary>
    [Fact]
    public void RunLibrary_StaleRun_ShowsLastReadAfterTime()
    {
        var localOffset = ReadAt.ToLocalTime().Offset;
        var storedTime = ReadAt.ToOffset(localOffset == TimeSpan.Zero ? TimeSpan.FromHours(1) : TimeSpan.Zero);
        LibraryRun run = new("run", "Stale run", [], AgentMode.Tune, "Revision 01", "Active", ReadAt)
        {
            StaleSince = storedTime
        };
        var library = Render<RunLibrary>(parameters => parameters.Add(p => p.Runs, new[] { run }));

        Assert.Equal(StaleNote, library.Find("time + span").TextContent);
    }

    /// <summary>Retains the deck from the last successful status read.</summary>
    [Fact]
    public async Task AgentWorkbench_StatusFailsAfterSuccessfulOpen_KeepsRunViewWithStaleNoteAndNotice()
    {
        var root = Directory.CreateTempSubdirectory("deckflow-workbench-");
        try
        {
            Services.AddStoreBackedAgentWorkbench(root.FullName);
            Services.AddSingleton(AgentRunServiceTests.RunClock);
            var runner = new FakeAgentCliRunner();
            Services.AddSingleton<IAgentCliRunner>(runner);
            var (runId, revisionId) = AgentRunServiceTests.WriteRun(root.FullName, Services, AgentMode.Tune);
            runner.Enqueue(AgentRunServiceTests.CliResult(AgentCliCompletion.Exited, 0,
                AgentRunServiceTests.StatusReply(runId, revisionId)));
            runner.Enqueue(AgentRunServiceTests.CliResult(AgentCliCompletion.Exited, 4,
                AgentRunServiceTests.StatusReply(runId, revisionId, ok: false,
                    error: """{"code":"StateCorrupt","message":"Run state could not be read."}""")));
            Navigate(runId);

            var first = Render<AgentWorkbench>();
            AgentWorkbenchPageTests.WaitForWorkbenchLoad(first);
            Assert.Contains("Island", first.Find("#workbench-deck").TextContent);
            Assert.DoesNotContain(StaleNote, first.Markup);
            await this.DisposeComponentsOnDispatcherAsync();

            var reopened = Render<AgentWorkbench>();
            AgentWorkbenchPageTests.WaitForWorkbenchLoad(reopened);
            Assert.Contains("Island", reopened.Find("#workbench-deck").TextContent);
            Assert.Contains(StaleNote, reopened.Markup);
            Assert.Contains("The saved agent run state could not be read.",
                reopened.FindComponent<AgentCliFailureNotice>().Markup);
            Assert.Contains("Error code: StateCorrupt", reopened.Markup);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Refreshes the open run when its command ends.</summary>
    [Fact]
    public async Task AgentWorkbench_RunningCommandEnds_RerunsStatusAndClearsNotice()
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        using var reservation = Reserve(run.RunId);
        Navigate(run.RunId);
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        Assert.Equal(1, service.Count(run.RunId));
        Assert.Contains($"Still running: propose (started {ReadAt.ToLocalTime():HH:mm:ss}). Studio will show the result from the run status when it ends.",
            page.Markup);

        await page.InvokeAsync(reservation.Dispose).WaitAsync(TestTimeout);

        page.WaitForAssertion(() =>
        {
            Assert.Equal(2, service.Count(run.RunId));
            Assert.DoesNotContain("Still running:", page.Markup);
        });
    }

    /// <summary>Allows the next completion to refresh after an earlier refresh throws.</summary>
    [Fact]
    public async Task AgentWorkbench_CompletionRefreshThrows_NextCompletionRerunsStatus()
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        service.Throw(run.RunId, 2);
        Navigate(run.RunId);
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        using var first = Reserve(run.RunId);
        await page.InvokeAsync(first.Dispose).WaitAsync(TestTimeout);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => page.Instance.CompletionRefresh.WaitAsync(TestTimeout));
        using var second = Reserve(run.RunId);
        await page.InvokeAsync(second.Dispose).WaitAsync(TestTimeout);

        Assert.Equal(3, service.Count(run.RunId));
        await page.Instance.CompletionRefresh.WaitAsync(TestTimeout);
    }

    /// <summary>Stops reading status after the component is disposed or a load leaves no run to observe.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AgentWorkbench_CompletionAfterDisposalOrFailedLoad_SkipsStatusRead(bool failLoad)
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        if (failLoad)
        {
            service.Reject(run.RunId, 1, Reject("Status failed."));
        }

        Navigate(run.RunId);
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        using var command = Reserve(run.RunId);
        if (failLoad)
        {
            Assert.NotNull(page.Find("#run-library-heading"));
            await page.InvokeAsync(command.Dispose).WaitAsync(TestTimeout);
        }
        else
        {
            await this.DisposeComponentsOnDispatcherAsync();
            command.Dispose();
        }

        Assert.Equal(1, service.Count(run.RunId));
    }

    /// <summary>Ignores a completion already queued on the dispatcher when disposal takes place.</summary>
    [Fact]
    public async Task AgentWorkbench_QueuedCompletionAfterDisposal_SkipsStatusRead()
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        Navigate(run.RunId);
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        using var command = Reserve(run.RunId);
        using var dispatched = new ManualResetEventSlim();

        await page.InvokeAsync(async () =>
        {
            var release = Task.Run(() =>
            {
                command.Dispose();
                dispatched.Set();
            });
            Assert.True(dispatched.Wait(TestTimeout));
            Assert.Equal(1, service.Count(run.RunId));
            await this.DisposeComponentsOnDispatcherAsync();
            await release.WaitAsync(TestTimeout);
        }).WaitAsync(TestTimeout);

        await Renderer.Dispatcher.InvokeAsync(() => Assert.Equal(1, service.Count(run.RunId))).WaitAsync(TestTimeout);
    }

    /// <summary>Passes the skipped folder count from the coordinator into the library.</summary>
    [Fact]
    public void AgentWorkbench_ListingSkipsFolders_PassesCountToLibrary()
    {
        Services.AddPreviewAgentWorkbench();
        ArrangeRuns();
        Services.GetRequiredService<AgentWorkbenchReadStatus>().SetSkipped(2);

        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        Assert.Equal(2, page.FindComponent<RunLibrary>().Instance.SkippedCount);
        Assert.Contains("2 run folders could not be read and were skipped.", page.Markup);
    }

    /// <summary>Discards a successful refresh after navigation to another run.</summary>
    [Fact]
    public Task AgentWorkbench_CompletionRefreshForRunAEndsAfterRunBOpens_KeepsRunBSnapshot() =>
        CheckLateRefreshAsync(failA: false, failB: false);

    /// <summary>Keeps failure notices scoped to the selected run.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AgentWorkbench_FailedCompletionRefreshForRunAAfterRunBOpens_ShowsNoNoticeOnRunB(bool failB) =>
        CheckLateRefreshAsync(failA: true, failB: failB);

    /// <summary>Retries the initial failed read when a command ended during that read.</summary>
    [Fact]
    public Task AgentWorkbench_FirstStatusFailsWhileCommandEnds_RefreshesOnceAndShowsRun() =>
        CheckCompletionDuringLoadAsync(failFirst: true);

    /// <summary>Applies the first snapshot before starting one pending refresh.</summary>
    [Fact]
    public Task AgentWorkbench_RunningCommandEndsDuringLoad_RerunsStatusOnceAfterApply() =>
        CheckCompletionDuringLoadAsync(failFirst: false);

    private async Task CheckLateRefreshAsync(bool failA, bool failB)
    {
        Services.AddPreviewAgentWorkbench();
        var runA = new FakeAgentServices(AgentMode.Tune);
        var runB = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(runA, runB);
        var gate = service.Hold(runA.RunId, 2);
        var failureA = failA ? Reject("Run A failed.") : null;
        var failureB = failB ? Reject("Run B failed.") : null;
        if (failureA is not null)
        {
            service.Reject(runA.RunId, 2, failureA);
        }

        if (failureB is not null)
        {
            service.Reject(runB.RunId, 1, failureB);
        }

        using var reservation = Reserve(runA.RunId);
        Navigate(runA.RunId);
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        Assert.Equal("Run " + runA.RunId.ToString("N")[..8], page.Find("h1").TextContent);
        try
        {
            await page.InvokeAsync(reservation.Dispose).WaitAsync(TestTimeout);
            Assert.Equal(2, service.Count(runA.RunId));
            var refresh = page.Instance.CompletionRefresh;
            Assert.False(refresh.IsCompleted);

            await page.InvokeAsync(() => Navigate(runB.RunId)).WaitAsync(TestTimeout);
            page.WaitForAssertion(() => AssertRunB(page, runB.RunId, failureB));

            gate.Release.SetResult();
            await refresh.WaitAsync(TestTimeout);
            page.Render();
            AssertRunB(page, runB.RunId, failureB);
            Assert.DoesNotContain("Run A failed.", page.Markup);
            Assert.Equal(1, service.Count(runB.RunId));
        }
        finally
        {
            gate.Release.TrySetResult();
        }
    }

    private async Task CheckCompletionDuringLoadAsync(bool failFirst)
    {
        Services.AddPreviewAgentWorkbench();
        var run = new FakeAgentServices(AgentMode.Tune);
        var service = ArrangeRuns(run);
        var gate = service.Hold(run.RunId, 1);
        var refreshGate = service.Hold(run.RunId, 2);
        if (failFirst)
        {
            service.Reject(run.RunId, 1, Reject("First status failed."));
        }

        using var reservation = Reserve(run.RunId);
        Navigate(run.RunId);
        var page = Render<AgentWorkbench>();
        try
        {
            Assert.Equal(1, service.Count(run.RunId));
            await page.InvokeAsync(reservation.Dispose).WaitAsync(TestTimeout);
            Assert.Equal(1, service.Count(run.RunId));
            gate.Release.SetResult();
            await refreshGate.Entered.Task.WaitAsync(TestTimeout);
            if (!failFirst)
            {
                page.WaitForAssertion(() => Assert.Equal("Run " + run.RunId.ToString("N")[..8], page.Find("h1").TextContent));
            }

            var refresh = Task.CompletedTask;
            await page.InvokeAsync(() => { refresh = page.Instance.CompletionRefresh; }).WaitAsync(TestTimeout);
            refreshGate.Release.SetResult();
            await refresh.WaitAsync(TestTimeout);
            page.WaitForAssertion(() => Assert.Equal("Run " + run.RunId.ToString("N")[..8], page.Find("h1").TextContent));
            Assert.Empty(page.FindComponents<AgentCliFailureNotice>());
            Assert.DoesNotContain("Still running:", page.Markup);
            Assert.Equal(2, service.Count(run.RunId));
        }
        finally
        {
            gate.Release.TrySetResult();
            refreshGate.Release.TrySetResult();
        }
    }

    private static string StaleNote => $"(last read {ReadAt.ToLocalTime():HH:mm:ss}; the latest read failed)";

    private (FakeAgentCliRunner Runner, Guid RunId, AgentCliRunResult Status) ArrangeStoredRun(
        DirectoryInfo root, bool unreadableHistory, bool connectFinish = false)
    {
        var runner = new FakeAgentCliRunner();
        TimeProvider clock = RunClock;
        Services.AddStoreBackedAgentWorkbench(root.FullName);
        Services.AddSingleton<IAgentCliRunner>(runner);
        if (connectFinish)
        {
            var manualClock = new ManualAgentTimeProvider();
            manualClock.Advance(ReadAt - DateTimeOffset.UnixEpoch);
            clock = manualClock;

            var proposals = new FakeAgentServices(AgentMode.Tune);
            // Why: Finish must leave the status read to the queued CLI responses.
            proposals.FinishCompletion.SetResult(AgentWorkbenchResult<AgentRunOutcome>.Rejected(
                Guid.NewGuid(), "Finish declined.", null));
            Services.AddSingleton<IAgentProposalService>(proposals);
        }
        Services.AddSingleton(clock);
        var (runId, revisionId) = WriteRun(root.FullName, Services, AgentMode.Tune);
        if (unreadableHistory)
        {
            var statePath = StatePath(root.FullName, runId);
            foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(statePath)!, "*", SearchOption.AllDirectories))
            {
                if (path != statePath)
                {
                    File.WriteAllText(path, "garbage");
                }
            }
        }

        var status = StatusReply(runId, revisionId);
        if (connectFinish)
        {
            status = status.Replace("\"Finalized\"", "\"Active\"", StringComparison.Ordinal);
        }

        return (runner, runId, CliResult(AgentCliCompletion.Exited, 0, status));
    }

    private static AgentCliRunResult WithCard(AgentCliRunResult status, string name)
    {
        var reply = System.Text.Encoding.UTF8.GetString(status.Stdout);
        return CliResult(AgentCliCompletion.Exited, 0, reply.Replace("Island", name, StringComparison.Ordinal));
    }

    private static void AssertUnreadableHistory(IRenderedComponent<AgentWorkbench> page)
    {
        Assert.Contains(page.FindAll("[role='alert']"), alert =>
            alert.TextContent.Trim() == AgentWorkbenchMessages.RunFolderUnreadable);
        Assert.DoesNotContain("No revisions to display.", page.Markup);
    }

    [Fact]
    public void ChangeSource_EditedDraftWithStoredFailure_ClearsApprovalAndAdvancesSourceVersion()
    {
        ArrangePreview(new FakeAgentSetupCheck(FakeAgentSetupCheck.Ready(Root)));
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = new AgentRunDraftState
        {
            Source = "https://archidekt.com/decks/123",
            ApproveAllLegal = true,
            Import = AgentRunSetupWizardTests.SuccessfulDraft(),
            ImportFailure = new("Draft failed.", "draft_failed", Guid.NewGuid(), [])
        };
        session.Draft = (draft, 1);
        session.SetupVisible = true;
        var version = draft.SourceVersion;
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        page.Find("input[type=url]").Input("https://archidekt.com/decks/1234");

        Assert.False(draft.ApproveAllLegal);
        Assert.NotEqual(version, draft.SourceVersion);
        Assert.Null(draft.ImportFailure);
        Assert.Null(draft.Import);
    }

    private void ArrangePreview(FakeAgentSetupCheck setup)
    {
        Services.AddPreviewAgentWorkbench();
        Services.AddSingleton<IAgentSetupCheck>(setup);
    }

    private ScriptedRunService ArrangeRuns(params FakeAgentServices[] runs)
    {
        var service = new ScriptedRunService(runs);
        Services.AddSingleton<IAgentRunService>(service);
        return service;
    }

    private AgentCliFailure Reject(string sentence)
    {
        var failure = new AgentCliFailure(sentence, "StateCorrupt", Guid.NewGuid(), [new("Status", "Read failed")]);
        Services.GetRequiredService<AgentCliFailureJournal>().Record(failure);
        return failure;
    }

    private IDisposable Reserve(Guid runId) =>
        Services.GetRequiredService<AgentCliInFlightRegistry>().TryBegin(new(Guid.NewGuid(), runId, "propose", ReadAt), out _)
        ?? throw new InvalidOperationException("Expected a reservation for the test run.");

    private void Navigate(Guid runId) =>
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={runId}");

    private static void AssertRoot(IRenderedComponent<AgentWorkbench> page, string root)
    {
        var line = page.FindComponent<AgentRunRootLine>();
        Assert.Equal($"Run root in use: {root}", line.Find("p").TextContent);
        Assert.Equal(root, line.Find("code").TextContent);
    }

    private static void AssertRunB(IRenderedComponent<AgentWorkbench> page, Guid runId, AgentCliFailure? failure)
    {
        if (failure is null)
        {
            Assert.Equal("Run " + runId.ToString("N")[..8], page.Find("h1").TextContent);
            Assert.Empty(page.FindComponents<AgentCliFailureNotice>());
        }
        else
        {
            Assert.Empty(page.FindAll("#workbench-stage"));
            var notice = page.FindComponent<AgentCliFailureNotice>();
            Assert.Contains(failure.Sentence, notice.Markup);
            Assert.Contains(failure.CorrelationId.ToString(), notice.Markup);
        }
    }

    private sealed class StatusGate
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ScriptedRunService(FakeAgentServices[] runs) : IAgentRunService
    {
        private readonly Dictionary<Guid, FakeAgentServices> _runs = runs.ToDictionary(run => run.RunId);
        private readonly Dictionary<Guid, int> _calls = [];
        private readonly Dictionary<(Guid Run, int Call), StatusGate> _gates = [];
        private readonly Dictionary<(Guid Run, int Call), AgentCliFailure> _failures = [];
        private readonly HashSet<(Guid Run, int Call)> _throws = [];

        internal int ListCalls { get; private set; }
        internal string? ListFailure { get; set; }
        internal (Guid Run, string Message)? HistoryFailure { get; set; }
        internal (Guid Run, string Message)? DetailFailure { get; set; }
        internal IReadOnlyList<AgentRunDeckEntry>? StatusDeck { get; set; }
        internal StatusGate? HistoryGate { get; set; }

        internal int Count(Guid runId) => _calls.GetValueOrDefault(runId);

        internal void Reject(Guid runId, int call, AgentCliFailure failure) => _failures.Add((runId, call), failure);

        internal void Throw(Guid runId, int call) => _throws.Add((runId, call));

        internal StatusGate Hold(Guid runId, int call)
        {
            var gate = new StatusGate();
            _gates.Add((runId, call), gate);
            return gate;
        }

        public async Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken)
        {
            var call = _calls[runId] = Count(runId) + 1;
            if (_throws.Contains((runId, call)))
            {
                throw new InvalidOperationException("Status read failed.");
            }

            var result = _failures.TryGetValue((runId, call), out var failure)
                ? new AgentWorkbenchResult<AgentRunStatus>
                {
                    Outcome = AgentWorkbenchOutcome.Rejected,
                    OperationId = failure.CorrelationId,
                    Message = "Status rejected."
                }
                : await _runs[runId].GetStatusAsync(runId, cancellationToken);

            if (_gates.TryGetValue((runId, call), out var gate))
            {
                gate.Entered.SetResult();
                await gate.Release.Task.WaitAsync(TestTimeout, cancellationToken);
            }

            return result.Value is { } status && StatusDeck is { } deck
                ? result with { Value = status with { Decklist = deck } }
                : result;
        }

        public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(
            AgentRunListFilter filter, CancellationToken cancellationToken)
        {
            ListCalls++;
            if (ListFailure is { } message)
            {
                return Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.ExecutionFailure(Guid.NewGuid(), message));
            }

            return Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.Succeeded(Guid.NewGuid(), [], "Listed runs."));
        }

        public async Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(
            Guid runId, CancellationToken cancellationToken)
        {
            var result = HistoryFailure is { } history && history.Run == runId
                ? AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>.ExecutionFailure(Guid.NewGuid(), history.Message)
                : await _runs[runId].GetRevisionHistoryAsync(runId, cancellationToken);
            if (HistoryGate is { } gate)
            {
                gate.Entered.SetResult();
                await gate.Release.Task.WaitAsync(TestTimeout, cancellationToken);
            }

            return result;
        }

        public Task<AgentWorkbenchResult<AgentRunOutcome>> GetOutcomeAsync(Guid runId,
            CancellationToken cancellationToken = default) =>
            _runs[runId].GetOutcomeAsync(runId, cancellationToken);

        public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(
            Guid runId, Guid revisionId, CancellationToken cancellationToken) =>
            DetailFailure is { } detail && detail.Run == runId
                ? Task.FromResult(AgentWorkbenchResult<AgentRunRevisionDetail>.ExecutionFailure(Guid.NewGuid(), detail.Message))
                : _runs[runId].GetRevisionAsync(runId, revisionId, cancellationToken);

        public Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(
            AgentDraftRunSpecRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AgentRunInitializationResult> InitializeAsync(
            AgentInitializeRunRequest request, AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
