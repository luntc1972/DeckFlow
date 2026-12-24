using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Studio.Tests.Services.Agent.AgentFirstActionCheckTests;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the workbench library against an isolated run store.</summary>
public sealed class AgentRunLibraryTests : BunitContext
{
    private const string EmptyHeading = "No runs found.";
    private const string EmptyBody = "Select New run to start one.";

    [Fact]
    public void RunLibrary_StoredActivityTime_UsesRunPageLocalTimeFormat()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+03:00", TimeSpan.FromHours(3), "UTC+03:00", "UTC+03:00");
        var clock = new ManualAgentTimeProvider { Zone = zone };
        Services.AddSingleton<TimeProvider>(clock);
        var activity = DateTimeOffset.UnixEpoch.AddHours(12).AddMinutes(34);
        var run = new DeckFlow.Studio.Models.Agent.AgentRunSummary(
            "run", "Stored run", [], AgentMode.Tune, "Initial", "Active", activity);

        var library = Render<DeckFlow.Studio.Shared.Agent.RunLibrary>(p => p.Add(x => x.Runs, [run]));

        Assert.Equal("15:34", library.Find(".run-library time").TextContent);
    }

    /// <summary>Lists two stored runs and reopens the older one from its library URL.</summary>
    [Fact]
    public async Task RunLibrary_TwoStoredRuns_ListsBothAndOpensOlderRun()
    {
        using var folder = new RunFolder();
        ConfigureStore(folder);
        var clock = new ManualAgentTimeProvider();
        var runner = new FakeAgentCliRunner();
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddSingleton<IAgentCliRunner>(runner);
        var store = CreateStore(folder, clock);
        var older = CreateRun(store, clock, Guid.NewGuid());
        clock.Advance(TimeSpan.FromMinutes(1));
        var newer = CreateRun(store, clock, Guid.NewGuid());
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(older.RunId, older.CurrentRevisionId)));

        var page = OpenWorkbench();
        Assert.Equal(new[] { RunLink(newer.RunId), RunLink(older.RunId) },
            page.FindAll(".run-library a").Select(link => link.GetAttribute("href")));
        AssertNoPreview(page);
        var olderLink = page.Find($".run-library a[href='{RunLink(older.RunId)}']");
        var href = Assert.IsType<string>(olderLink.GetAttribute("href"));
        Assert.EndsWith($"?run={older.RunId:D}", href);
        await DisposeComponentsAsync();

        var reopened = OpenWorkbench(href);
        Assert.EndsWith($"/{href}", Navigation.Uri);
        Assert.Contains("Island", reopened.Find("#workbench-deck").TextContent);
        Assert.Equal(older.RunId, Assert.Single(runner.Invocations).RunId);
    }

    /// <summary>Shows the empty guidance for a configured CLI with no stored runs.</summary>
    [Fact]
    public void RunLibrary_EmptyStore_ShowsBothEmptyMessagesWithoutPreview()
    {
        using var folder = new RunFolder();
        // The run store rejects directories with group or other permissions off Windows.
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder.RunsPath);
        }
        else
        {
            Directory.CreateDirectory(folder.RunsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        ConfigureStore(folder);

        var page = OpenWorkbench();

        Assert.Contains(EmptyHeading, page.Markup);
        Assert.Contains(EmptyBody, page.Markup);
        Assert.Empty(page.FindAll(".run-library a"));
        Assert.Empty(Library(page).QuerySelectorAll("[role='alert']"));
        AssertNoPreview(page);
    }

    /// <summary>Shows only the failure message when the store cannot be listed.</summary>
    [Fact]
    public void RunLibrary_FailedListing_ShowsAlertWithoutEmptyMessagesOrPreview()
    {
        using var folder = new RunFolder();
        File.WriteAllText(folder.RunsPath, string.Empty);
        ConfigureStore(folder);

        var page = OpenWorkbench();

        Assert.Equal("Studio could not read the run folder. Check the Agent Workbench setup.",
            Assert.Single(Library(page).QuerySelectorAll("[role='alert']")).TextContent.Trim());
        AssertNoEmptyMessages(page);
        Assert.Empty(page.FindAll(".run-library a"));
        AssertNoPreview(page);
    }

    /// <summary>Shows the skipped-folder count alongside the readable run.</summary>
    [Fact]
    public void RunLibrary_UnreadableFolder_ShowsCountAndReadableRun()
    {
        using var folder = new RunFolder();
        ConfigureStore(folder);
        var (runId, _) = WriteRun(folder.Root.FullName, Services, AgentMode.Tune);
        var unreadableId = Guid.NewGuid();
        var statePath = StatePath(folder.Root.FullName, unreadableId);
        Directory.CreateDirectory(Path.Combine(folder.RunsPath, unreadableId.ToString("D")));
        File.WriteAllText(statePath, "invalid state");

        var page = OpenWorkbench();

        Assert.Contains("1 run folder could not be read and was skipped. The Studio log lists why.", page.Markup);
        Assert.Equal(RunLink(runId), Assert.Single(page.FindAll(".run-library a")).GetAttribute("href"));
        AssertNoEmptyMessages(page);
        AssertNoPreview(page);
    }

    /// <summary>Shows filter-specific copy when a stored run does not match.</summary>
    [Fact]
    public void RunLibrary_UnmatchedMode_ShowsFilterMessageWithoutEmptyMessages()
    {
        using var folder = new RunFolder();
        ConfigureStore(folder);
        var (runId, _) = WriteRun(folder.Root.FullName, Services, AgentMode.Tune);
        var page = OpenWorkbench();
        Assert.Equal(RunLink(runId), Assert.Single(page.FindAll(".run-library a")).GetAttribute("href"));

        Assert.Single(Library(page).QuerySelectorAll("select"),
            select => select.QuerySelector("option[value='Trim']") is not null).Change(nameof(AgentMode.Trim));

        Assert.Contains("No runs match these filters.", page.Markup);
        AssertNoEmptyMessages(page);
        Assert.Empty(page.FindAll(".run-library a"));
    }

    /// <summary>Shows the run saved by the fake CLI when the owner returns to the library.</summary>
    [Fact]
    public async Task RunLibrary_AfterCliInitialization_ListsCreatedRunOnReturn()
    {
        using var folder = new RunFolder();
        ConfigureStore(folder);
        var runner = new InitializingCliRunner(folder, Services);
        Services.AddSingleton(RunClock);
        Services.AddSingleton<IAgentCliRunner>(runner);
        var library = OpenWorkbench();
        Assert.Empty(library.FindAll(".run-library a"));

        var result = await Services.GetRequiredService<IAgentRunService>()
            .InitializeAsync(InitializeRequest(), CreateContext());
        Assert.Equal(AgentRunInitializationKind.Created, result.Kind);
        var runId = Assert.IsType<Guid>(result.RunId);
        await DisposeComponentsAsync();

        var opened = OpenWorkbench(RunLink(runId));
        Assert.Contains("Island", opened.Find("#workbench-deck").TextContent);
        await opened.Find("button.run-library-link").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.EndsWith("/agent-workbench", Navigation.Uri);
        Assert.Equal(RunLink(runId), Assert.Single(opened.FindAll(".run-library a")).GetAttribute("href"));
        AssertNoPreview(opened);
    }

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private void ConfigureStore(RunFolder folder) =>
        Services.AddStoreBackedAgentWorkbench(folder.Root.FullName, Path.Combine(folder.Root.FullName, "deckflow.exe"));

    private AgentRunStore CreateStore(RunFolder folder, TimeProvider clock) =>
        new(folder.Root.FullName, Services.GetRequiredService<IAgentRunRootProbe>(), clock, retryCount: 0);

    private IRenderedComponent<AgentWorkbench> OpenWorkbench(string path = "agent-workbench")
    {
        Navigation.NavigateTo(path);
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        return page;
    }

    private static string RunLink(Guid runId) => $"agent-workbench?run={runId:D}";

    private static AngleSharp.Dom.IElement Library(IRenderedComponent<AgentWorkbench> page) =>
        page.Find("section[aria-labelledby='run-library-heading']");

    private static void AssertNoEmptyMessages(IRenderedComponent<AgentWorkbench> page)
    {
        Assert.DoesNotContain(EmptyHeading, page.Markup);
        Assert.DoesNotContain(EmptyBody, page.Markup);
    }

    private static void AssertNoPreview(IRenderedComponent<AgentWorkbench> page)
    {
        Assert.DoesNotContain("Sample data", page.Markup);
        Assert.Empty(page.FindAll(".run-library a[href*='sample-']"));
    }

    private sealed class RunFolder : IDisposable
    {
        internal DirectoryInfo Root { get; } = Directory.CreateTempSubdirectory("deckflow-library-");

        internal string RunsPath => Path.Combine(Root.FullName, "agent-runs");

        public void Dispose() => Root.Delete(recursive: true);
    }

    private sealed class InitializingCliRunner(RunFolder folder, IServiceProvider services) : IAgentCliRunner
    {
        private Guid _runId;
        private Guid _revisionId;

        public Task<AgentCliRunResult> RunAsync(AgentCliInvocation invocation, CancellationToken cancellationToken = default)
        {
            if (invocation.ExpectedCommand == "init")
            {
                (_runId, _revisionId) = WriteRun(folder.Root.FullName, services, AgentMode.Tune);
                return Task.FromResult(CliResult(AgentCliCompletion.Exited, 0,
                    $$"""{"schemaVersion":1,"command":"init","ok":true,"runId":"{{_runId}}"}"""));
            }

            Assert.Equal("status", invocation.ExpectedCommand);
            Assert.Equal(_runId, invocation.RunId);
            return Task.FromResult(CliResult(AgentCliCompletion.Exited, 0, StatusReply(_runId, _revisionId)));
        }
    }
}
