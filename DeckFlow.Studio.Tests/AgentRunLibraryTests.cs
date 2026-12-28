using System.Text.Json;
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
    public async Task RunLibrary_SavedDraftTwins_ShowsCapNoticeAndRoutesActionsById()
    {
        var clock = new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc };
        Services.AddSingleton<TimeProvider>(clock);
        var first = new AgentRunDraftSummary(Guid.NewGuid(), "First + Second · Tune", DateTimeOffset.UnixEpoch);
        var second = first with { Id = Guid.NewGuid() };
        Guid resumed = default;
        Guid discarded = default;
        var library = Render<DeckFlow.Studio.Shared.Agent.RunLibrary>(parameters => parameters
            .Add(component => component.SavedDrafts, [first, second])
            .Add(component => component.OlderDraftCount, 2)
            .Add(component => component.OnResumeDraft, id => { resumed = id; })
            .Add(component => component.OnDiscardDraft, id => { discarded = id; }));

        Assert.Contains("Saved drafts", library.Markup);
        Assert.Contains("2 older drafts are not shown.", library.Markup);
        Assert.Collection(library.FindAll("section[aria-labelledby='saved-drafts-heading'] li span"),
            row => Assert.Equal("First + Second · Tune · saved 1970-01-01 00:00", row.TextContent),
            row => Assert.Equal("First + Second · Tune · saved 1970-01-01 00:00", row.TextContent));
        var buttons = library.FindAll("button[aria-label^='Resume draft:']");
        Assert.NotEqual(buttons[0].GetAttribute("aria-label"), buttons[1].GetAttribute("aria-label"));

        await buttons[1].ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await library.Find("button[aria-label^='Discard draft:']")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(second.Id, resumed);
        Assert.Equal(first.Id, discarded);
    }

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
        var clock = new ManualAgentTimeProvider
        {
            Zone = TimeZoneInfo.CreateCustomTimeZone("UTC+03:00", TimeSpan.FromHours(3), "UTC+03:00", "UTC+03:00")
        };
        var runner = new FakeAgentCliRunner();
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddSingleton<IAgentCliRunner>(runner);
        var store = CreateStore(folder, clock);
        var older = CreateRun(store, clock, Guid.Parse("deadbeef-0000-0000-0000-000000000001"));
        clock.Advance(TimeSpan.FromSeconds(1));
        var newer = CreateRun(store, clock, Guid.Parse("cafefeed-0000-0000-0000-000000000002"));
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(older.RunId, older.CurrentRevisionId)));

        var page = OpenWorkbench();
        Assert.Equal(new[] { RunLink(newer.RunId), RunLink(older.RunId) },
            page.FindAll(".run-library a").Select(link => link.GetAttribute("href")));
        AssertNoPreview(page);
        const string label = "Tune · 1970-01-01 03:00";
        var olderLink = page.Find($".run-library a[href='{RunLink(older.RunId)}']");
        var newerLink = page.Find($".run-library a[href='{RunLink(newer.RunId)}']");
        Assert.Equal(label, olderLink.TextContent);
        Assert.Equal(label, newerLink.TextContent);
        Assert.Equal(older.RunId.ToString("D"), olderLink.GetAttribute("title"));
        Assert.Equal(newer.RunId.ToString("D"), newerLink.GetAttribute("title"));
        Assert.Equal("deadbeef", page.Find($".run-library small[title='{older.RunId:D}']").TextContent);
        Assert.Equal("cafefeed", page.Find($".run-library small[title='{newer.RunId:D}']").TextContent);
        Assert.Contains($"{label} cafefeed", newerLink.Closest("li")!.TextContent);
        var href = Assert.IsType<string>(olderLink.GetAttribute("href"));
        Assert.EndsWith($"?run={older.RunId:D}", href);
        await this.DisposeComponentsOnDispatcherAsync();

        var reopened = OpenWorkbench(href);
        Assert.EndsWith($"/{href}", Navigation.Uri);
        var heading = reopened.Find("h1");
        Assert.Equal(label, heading.TextContent);
        Assert.Equal(older.RunId.ToString("D"), heading.GetAttribute("title"));
        Assert.Equal("deadbeef", reopened.Find($".run-heading small[title='{older.RunId:D}']").TextContent);
        Assert.Contains("Island", reopened.Find("#workbench-deck").TextContent);
        Assert.Equal(older.RunId, Assert.Single(runner.Invocations).RunId);
    }

    [Fact]
    public async Task RunHeader_PartnerRun_UsesLibraryCommanderSlotOrder()
    {
        using var folder = new RunFolder();
        ConfigureStore(folder);
        var clock = new ManualAgentTimeProvider
        {
            Zone = TimeZoneInfo.CreateCustomTimeZone("UTC+03:00", TimeSpan.FromHours(3), "UTC+03:00", "UTC+03:00")
        };
        var runner = new FakeAgentCliRunner();
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddSingleton<IAgentCliRunner>(runner);
        var runId = Guid.Parse("1234abcd-0000-0000-0000-000000000001");
        var tymna = Guid.NewGuid();
        var kraum = Guid.NewGuid();
        var startedAt = clock.GetUtcNow();
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = Guid.NewGuid().ToString("D"),
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = startedAt,
            Entries =
            [
                new() { CardId = kraum, Zone = AgentZone.CommandZone, Quantity = 1 },
                new() { CardId = tymna, Zone = AgentZone.CommandZone, Quantity = 1 }
            ]
        };
        var spec = new AgentRunSpec
        {
            RunId = runId,
            Mode = AgentMode.Tune,
            InitialDeckHash = revision.DeckHash,
            Commanders = [new() { CardId = tymna, Slot = 1 }, new() { CardId = kraum, Slot = 2 }],
            Authorization = new()
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                Mode = AgentMode.Tune,
                InputHash = revision.DeckHash,
                Budget = new()
                {
                    Limits = new() { Duration = TimeSpan.FromMinutes(5) },
                    StartedAt = startedAt,
                    Deadline = startedAt.AddMinutes(5)
                }
            }
        };
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, new Dictionary<Guid, AgentRunCatalogCard>
        {
            [tymna] = new() { Name = "Tymna the Weaver" },
            [kraum] = new() { Name = "Kraum, Ludevic's Opus" }
        });
        Assert.Null(CreateStore(folder, clock).Create(spec, revision,
            [JsonSerializer.SerializeToElement(catalog, new JsonSerializerOptions(JsonSerializerDefaults.Web))]).Error);
        var status = StatusReply(runId, revision.RevisionId).Replace("\"decklist\": [", $$"""
            "decklist": [
                {"cardId": "{{kraum}}", "name": "Kraum, Ludevic's Opus", "quantity": 1, "zone": "CommandZone"},
                {"cardId": "{{tymna}}", "name": "Tymna the Weaver", "quantity": 1, "zone": "CommandZone"},
            """);
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, status));
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, status));

        var page = OpenWorkbench(RunLink(runId));

        var heading = page.Find("h1");
        const string label = "Tymna the Weaver + Kraum, Ludevic's Opus · Tune · 1970-01-01 03:00";
        Assert.Equal(label, heading.TextContent);
        Assert.Equal(runId.ToString("D"), heading.GetAttribute("title"));
        Assert.Equal("1234abcd", page.Find($".run-heading small[title='{runId:D}']").TextContent);

        await page.Find("button.run-library-link").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        var link = Assert.Single(page.FindAll(".run-library a"));
        Assert.Equal(label, link.TextContent);
        var href = Assert.IsType<string>(link.GetAttribute("href"));
        await this.DisposeComponentsOnDispatcherAsync();

        var reopened = OpenWorkbench(href);
        Assert.Equal(label, reopened.Find("h1").TextContent);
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
        await this.DisposeComponentsOnDispatcherAsync();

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
        JSInterop.SetupWorkbenchJs();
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
