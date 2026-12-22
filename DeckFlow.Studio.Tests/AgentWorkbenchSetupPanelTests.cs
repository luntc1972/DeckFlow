using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.Tests.Services.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using LibraryRun = DeckFlow.Studio.Models.Agent.AgentRunSummary;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises setup and read notifications through the Workbench UI.</summary>
public sealed class AgentWorkbenchSetupPanelTests : BunitContext
{
    private const string Root = @"C:\fake-runs";
    private static readonly DateTimeOffset ReadAt = AgentRunServiceTests.RunStartedAt;

    /// <summary>Registers standard Studio page services.</summary>
    public AgentWorkbenchSetupPanelTests()
    {
        Services.AddScoped<NavRailState>();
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

    /// <summary>Loads the library on the existing page after setup is fixed.</summary>
    [Fact]
    public void AgentWorkbench_RecheckAfterFix_LoadsLibraryWithoutReload()
    {
        var setup = new FakeAgentSetupCheck(FakeAgentSetupCheck.NotReady(Root), FakeAgentSetupCheck.Ready(Root));
        ArrangePreview(setup);
        var page = Render<AgentWorkbench>();

        page.Find("button.btn-secondary").Click();

        page.WaitForAssertion(() => Assert.Equal("Run library", page.Find("#run-library-heading").TextContent));
        Assert.Empty(page.FindComponents<AgentSetupPanel>());
        Assert.Equal(2, setup.Calls);
    }

    /// <summary>Shows the configured root in both views.</summary>
    [Fact]
    public void AgentWorkbench_SetupReady_ShowsRootInLibraryAndRun()
    {
        Services.AddPreviewAgentWorkbench();
        var page = Render<AgentWorkbench>();
        AssertRoot(page, Root);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-tune");
        page.WaitForAssertion(() => Assert.Equal("Sample Tune run", page.Find("h1").TextContent));
        AssertRoot(page, Root);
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
            Assert.Contains("Island", first.Find("#workbench-deck").TextContent);
            Assert.DoesNotContain(StaleNote, first.Markup);
            await DisposeComponentsAsync();

            var reopened = Render<AgentWorkbench>();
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

        Assert.Equal(1, service.Count(run.RunId));
        Assert.Contains($"Still running: propose (started {ReadAt.ToLocalTime():HH:mm:ss}). Studio will show the result from the run status when it ends.",
            page.Markup);

        await page.InvokeAsync(reservation.Dispose);

        page.WaitForAssertion(() =>
        {
            Assert.Equal(2, service.Count(run.RunId));
            Assert.DoesNotContain("Still running:", page.Markup);
        });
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
        Assert.Equal(runA.RunId.ToString(), page.Find("h1").TextContent);
        try
        {
            await page.InvokeAsync(reservation.Dispose);
            Assert.Equal(2, service.Count(runA.RunId));
            var refresh = page.Instance.CompletionRefresh;
            Assert.False(refresh.IsCompleted);

            await page.InvokeAsync(() => Navigate(runB.RunId));
            page.WaitForAssertion(() => AssertRunB(page, runB.RunId, failureB));

            gate.Release.SetResult();
            await refresh;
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
            await page.InvokeAsync(reservation.Dispose);
            Assert.Equal(1, service.Count(run.RunId));
            gate.Release.SetResult();
            await refreshGate.Entered.Task;
            if (!failFirst)
            {
                page.WaitForAssertion(() => Assert.Equal(run.RunId.ToString(), page.Find("h1").TextContent));
            }

            var refresh = Task.CompletedTask;
            await page.InvokeAsync(() => { refresh = page.Instance.CompletionRefresh; });
            refreshGate.Release.SetResult();
            await refresh;
            page.WaitForAssertion(() => Assert.Equal(run.RunId.ToString(), page.Find("h1").TextContent));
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
            Assert.Equal(runId.ToString(), page.Find("h1").TextContent);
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

        internal int ListCalls { get; private set; }

        internal int Count(Guid runId) => _calls.GetValueOrDefault(runId);

        internal void Reject(Guid runId, int call, AgentCliFailure failure) => _failures.Add((runId, call), failure);

        internal StatusGate Hold(Guid runId, int call)
        {
            var gate = new StatusGate();
            _gates.Add((runId, call), gate);
            return gate;
        }

        public async Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken)
        {
            var call = _calls[runId] = Count(runId) + 1;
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
                await gate.Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(
            AgentRunListFilter filter, CancellationToken cancellationToken)
        {
            ListCalls++;
            return Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.Succeeded(Guid.NewGuid(), [], "Listed runs."));
        }

        public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(
            Guid runId, CancellationToken cancellationToken) =>
            _runs[runId].GetRevisionHistoryAsync(runId, cancellationToken);

        public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(
            Guid runId, Guid revisionId, CancellationToken cancellationToken) =>
            _runs[runId].GetRevisionAsync(runId, revisionId, cancellationToken);

        public Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(
            AgentDraftRunSpecRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentRunStatus>> InitializeAsync(
            AgentInitializeRunRequest request, AgentWorkbenchOperationContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
