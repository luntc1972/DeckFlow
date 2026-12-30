using System.Text.Json.Nodes;
using Bunit;
using DeckFlow.Studio.Services;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static DeckFlow.Studio.Tests.Services.Agent.AgentFirstActionCheckTests;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;
using AgentWorkbenchProposal = DeckFlow.Studio.Models.Agent.AgentWorkbenchProposal;
using AgentWorkbenchSnapshot = DeckFlow.Studio.Models.Agent.AgentWorkbenchSnapshot;
using AgentDeckGroupMode = DeckFlow.Studio.Models.Agent.AgentDeckGroupMode;
using AgentDisplayStatus = DeckFlow.Studio.Models.Agent.AgentDisplayStatus;
using AgentDisplayText = DeckFlow.Studio.Models.Agent.AgentDisplayText;
using FinishEvidenceLogger = DeckFlow.Studio.Tests.Services.Agent.FinishEvidenceLogger;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises the preview workbench through its Studio entry points.</summary>
public sealed class AgentWorkbenchPageTests : BunitContext
{
    /// <summary>Registers the sample-data run service for the Workbench.</summary>
    public AgentWorkbenchPageTests() : this(null)
    {
    }

    private AgentWorkbenchPageTests(string? sharedDraftDirectory)
    {
        JSInterop.SetupWorkbenchJs();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());
        Services.AddPreviewAgentWorkbench();
        Services.AddScoped<NavRailState>();
        Services.AddSingleton(_ => new TestDraftDirectory(sharedDraftDirectory));
        Services.AddSingleton(provider => new AgentRunDraftStorage(
            provider.GetRequiredService<TestDraftDirectory>().Path,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<AgentRunDraftStorage>>()));
    }

    private const string DeckGroupSelect = "select[name=deck-group-mode]";
    private const string DeckGroupStorageKey = "deckflow-studio-deck-group-mode";

    /// <summary>Checks that the grouping switch remains rendered and the chosen mode is restored across circuits. Focus retention is browser-only.</summary>
    [Fact]
    public async Task DeckGrouping_ChangedThenReopened_RestoresWithinStudioAndAcrossCircuits()
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey).SetResult(null);
        JSInterop.SetupVoid("sessionStorage.setItem", DeckGroupStorageKey, "Role").SetVoidResult();
        var page = OpenRun("sample-tune");
        var select = Assert.Single(page.FindAll(DeckGroupSelect));
        await select.ChangeAsync(new ChangeEventArgs { Value = "Role" });

        Assert.Single(page.FindAll(DeckGroupSelect));
        Assert.Equal("Role", DeckGroupingValue(page));
        var write = Assert.Single(JSInterop.Invocations["sessionStorage.setItem"]);
        var stored = Assert.IsType<string>(write.Arguments[1]);

        await this.DisposeComponentsOnDispatcherAsync();
        var reopened = OpenRun("sample-analyze");
        Assert.Equal("Role", DeckGroupingValue(reopened));
        Assert.Single(JSInterop.Invocations["sessionStorage.getItem"]);

        using var newCircuit = new BunitContext();
        newCircuit.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());
        newCircuit.Services.AddPreviewAgentWorkbench();
        newCircuit.Services.AddScoped<NavRailState>();
        newCircuit.JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey).SetResult(stored);
        newCircuit.Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-tune");
        var restored = newCircuit.Render<AgentWorkbench>();

        Assert.Equal("Role", DeckGroupingValue(restored));
    }

    /// <summary>Checks that storage accepts only exact mode names.</summary>
    [Theory]
    [InlineData("1")]
    [InlineData("role")]
    [InlineData("Unknown")]
    public void DeckGrouping_UnknownStoredName_UsesType(string stored)
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey).SetResult(stored);

        Assert.Equal("Type", DeckGroupingValue(OpenRun("sample-tune")));
    }

    /// <summary>Checks fallback for JavaScript and other storage exceptions.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeckGrouping_StorageReadThrows_UsesTypeWithoutError(bool jsException)
    {
        Services.GetRequiredService<AgentWorkbenchSessionState>().DeckGroupMode = AgentDeckGroupMode.Role;
        JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey).SetException<Exception>(jsException
            ? new Microsoft.JSInterop.JSException("Storage unavailable")
            : new InvalidOperationException("Storage unavailable"));

        Assert.Equal("Type", DeckGroupingValue(OpenRun("sample-tune")));
    }

    [Fact]
    public async Task DeckGrouping_FailedStorageRead_ReopenDoesNotRetry()
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey)
            .SetException(new Microsoft.JSInterop.JSException("Storage unavailable"));
        Assert.Equal("Type", DeckGroupingValue(OpenRun("sample-tune")));

        await this.DisposeComponentsOnDispatcherAsync();
        Assert.Equal("Type", DeckGroupingValue(OpenRun("sample-analyze")));

        Assert.Single(JSInterop.Invocations["sessionStorage.getItem"]);
    }

    [Fact]
    public async Task DeckGrouping_FailedStorageWrite_ReopenKeepsOwnerChoice()
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey).SetResult(null);
        JSInterop.SetupVoid("sessionStorage.setItem", DeckGroupStorageKey, "Role")
            .SetException(new Microsoft.JSInterop.JSException("Storage unavailable"));
        var page = OpenRun("sample-tune");

        await page.Find(DeckGroupSelect).ChangeAsync(new ChangeEventArgs { Value = "Role" });

        Assert.Equal("Role", DeckGroupingValue(page));
        Assert.Single(JSInterop.Invocations["sessionStorage.setItem"]);
        await this.DisposeComponentsOnDispatcherAsync();
        Assert.Equal("Role", DeckGroupingValue(OpenRun("sample-analyze")));
    }

    /// <summary>Checks that a cancelled read preserves the circuit preference.</summary>
    [Fact]
    public void DeckGrouping_CancelledStorageRead_KeepsSessionRoleWithoutError()
    {
        Services.GetRequiredService<AgentWorkbenchSessionState>().DeckGroupMode = AgentDeckGroupMode.Role;
        JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey).SetException(new OperationCanceledException());

        Assert.Equal("Role", DeckGroupingValue(OpenRun("sample-tune")));
        Assert.Single(JSInterop.Invocations["sessionStorage.getItem"]);
    }

    /// <summary>Checks that a late read triggers a render.</summary>
    [Fact]
    public void DeckGrouping_LateStorageAnswer_RendersStoredRoleWithoutUserEvent()
    {
        var pending = JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey);
        var page = OpenRun("sample-tune");
        Assert.Equal("Type", DeckGroupingValue(page));

        pending.SetResult("Role");

        page.WaitForAssertion(() => Assert.Equal("Role", DeckGroupingValue(page)));
    }

    /// <summary>Checks that a late read cannot replace an explicit selection.</summary>
    [Fact]
    public async Task DeckGrouping_OwnerChangesBeforeStorageAnswers_KeepsOwnerChoice()
    {
        var pending = JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey);
        JSInterop.SetupVoid("sessionStorage.setItem", DeckGroupStorageKey, "Role").SetVoidResult();
        var page = OpenRun("sample-tune");

        await page.Find(DeckGroupSelect).ChangeAsync(new ChangeEventArgs { Value = "Role" });
        await page.InvokeAsync(() => { pending.SetResult("Type"); });
        await page.InvokeAsync(() => Assert.Equal("Role", DeckGroupingValue(page)));
        Assert.Equal(AgentDeckGroupMode.Role, Services.GetRequiredService<AgentWorkbenchSessionState>().DeckGroupMode);
    }

    /// <summary>Checks that both revision views honor the detail state even when a card has details.</summary>
    [Theory]
    [InlineData(AgentCardDetailState.NotStored, "This run was created before card details were stored, so the list is not grouped.")]
    [InlineData(AgentCardDetailState.Unreadable, "Card details could not be read, so the list is not grouped.")]
    public void DeckGrouping_UnavailableDetailsOnCurrentAndHistoricalRevisions_UsesFlatList(
        AgentCardDetailState state, string note)
    {
        StubFocusInterop();
        var agent = Connect(AgentMode.Tune);
        agent.DeckDetailState = state;
        agent.HistoricalLabel = "Previous deck";
        agent.RevisionDeck =
        [
            new()
            {
                CardId = Guid.NewGuid(),
                Name = "Leader",
                Quantity = 1,
                Zone = AgentZone.CommandZone,
                TypeLine = "Legendary Creature",
                Categories = ["Added category"]
            }
        ];
        var page = OpenRun(agent.RunId.ToString());
        AssertFlatDeck();

        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Previous deck"));

        Assert.Contains("Selected revision Previous deck", page.Find("#workbench-deck").TextContent);
        AssertFlatDeck();

        void AssertFlatDeck()
        {
            Assert.Empty(page.FindAll("#workbench-deck select[name=deck-group-mode], #workbench-deck h3.deck-group-heading"));
            Assert.Equal(note, page.Find("#workbench-deck .deck-group-note").TextContent);
            Assert.Equal("Commander", page.Find("#workbench-deck .deck-card-list .workbench-marker").TextContent);
        }
    }

    [Fact]
    public async Task DeckGrouping_HistoricalRevision_UsesCategoryFlagAndSavesMode()
    {
        StubFocusInterop();
        JSInterop.Setup<string?>("sessionStorage.getItem", DeckGroupStorageKey).SetResult(null);
        JSInterop.SetupVoid("sessionStorage.setItem", DeckGroupStorageKey, "Role").SetVoidResult();
        var agent = Connect(AgentMode.Tune);
        agent.DeckDetailState = AgentCardDetailState.Available;
        agent.CategoryDataAvailable = true;
        agent.RevisionDeck =
        [
            new()
            {
                CardId = Guid.NewGuid(),
                Name = "Leader",
                Quantity = 1,
                Zone = AgentZone.CommandZone,
                TypeLine = "Legendary Creature",
                Categories = ["Added category"]
            }
        ];
        var page = OpenRun(agent.RunId.ToString());
        FindButton(page, "History").Click();
        FindButton(page, "Historical").Click();
        Assert.Contains("Selected revision Historical", page.Find("#workbench-deck").TextContent);

        Assert.True(page.FindComponent<DeckPanel>().Instance.CategoryDataAvailable);
        await page.Find(DeckGroupSelect).ChangeAsync(new ChangeEventArgs { Value = "Role" });

        Assert.Equal("Role", DeckGroupingValue(page));
        Assert.Single(JSInterop.Invocations["sessionStorage.setItem"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Proposal_MissingGoalChanges_ShowsUnavailableOnlyWhenRunHasGoals(bool hasGoals)
    {
        StubFocusInterop();
        var agent = Connect(AgentMode.Tune);
        if (hasGoals)
        {
            agent.RevisionGoal = new()
            {
                GoalIndex = 0,
                Goal = new(),
                Status = AgentGoalEvaluationStatus.Unknown,
                Reason = "Goal is unknown"
            };
        }

        await SeedEligibleProposalAsync(agent);
        using var page = OpenRun(agent.RunId.ToString());
        FindProposalsButton(page).Click();
        var unavailable = page.Find(".proposal-measured").QuerySelectorAll("p")
            .Any(paragraph => paragraph.TextContent.Trim() == "Goal changes unavailable.");

        Assert.Equal(hasGoals, unavailable);
    }

    private static string DeckGroupingValue(IRenderedComponent<AgentWorkbench> page) =>
        Assert.IsType<string>(Assert.IsAssignableFrom<AngleSharp.Html.Dom.IHtmlSelectElement>(page.Find(DeckGroupSelect)).Value);

    [Fact]
    public void NavMenuLinksToAgentWorkbench()
    {
        JSInterop.Setup<string>("studioTheme.get").SetResult("light");
        var menu = Render<NavMenu>();

        Assert.Equal("Agent Workbench", menu.Find("a[href='agent-workbench']").TextContent.Trim());
    }

    [Fact]
    public void LibraryListsBothPreviewRuns()
    {
        var page = Render<AgentWorkbench>();

        Assert.Equal("Sample Tune run", page.Find("a[href='agent-workbench?run=sample-tune']").TextContent);
        Assert.Equal("Sample Analyze run", page.Find("a[href='agent-workbench?run=sample-analyze']").TextContent);
        Assert.False(FindButton(page, "New run").HasAttribute("disabled"));
    }

    /// <summary>Checks that a bare Workbench URL restores the last opened run.</summary>
    [Fact]
    public async Task BareWorkbenchReopensLastRun()
    {
        var initial = OpenRun("sample-tune");
        initial.WaitForAssertion(() => Assert.Equal("Sample Tune run", initial.Find("h1").TextContent.Trim()));
        await this.DisposeComponentsOnDispatcherAsync();

        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/agent-workbench");
        var page = Render<AgentWorkbench>();

        page.WaitForAssertion(() =>
        {
            Assert.EndsWith("/agent-workbench?run=sample-tune", navigation.Uri);
            Assert.Equal("Sample Tune run", page.Find("h1").TextContent.Trim());
        });
    }

    /// <summary>Checks that leaving via Run library forgets the open run.</summary>
    [Fact]
    public async Task RunLibraryClearsRememberedRunForLaterVisits()
    {
        var page = OpenRun("sample-tune");
        FindButton(page, "Run library").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".run-library")));
        Assert.Null(Services.GetRequiredService<AgentWorkbenchSessionState>().LastRunId);

        await this.DisposeComponentsOnDispatcherAsync();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/");
        navigation.NavigateTo("/agent-workbench");
        var reopened = Render<AgentWorkbench>();

        reopened.WaitForAssertion(() => Assert.NotNull(reopened.Find(".run-library")));
        Assert.EndsWith("/agent-workbench", navigation.Uri);
    }

    /// <summary>Checks that reopening an evicted run stops after one navigation.</summary>
    [Fact]
    public async Task MissingRememberedRunShowsLibraryAfterOneNavigation()
    {
        var agent = Connect(AgentMode.Tune);
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);
        page.WaitForAssertion(() => Assert.Equal(runId,
            Services.GetRequiredService<AgentWorkbenchSessionState>().LastRunId));
        await this.DisposeComponentsOnDispatcherAsync();
        agent.StatusMissing = true;

        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/agent-workbench");
        var destinations = new List<string>();
        navigation.LocationChanged += (_, args) => destinations.Add(args.Location);
        var reopened = Render<AgentWorkbench>();

        reopened.WaitForAssertion(() =>
        {
            Assert.NotNull(reopened.Find(".run-library"));
            var alert = reopened.Find("[role='alert']");
            Assert.Equal("Status missing", alert.QuerySelector("p")!.TextContent);
            Assert.Contains("Error code: none ·", alert.TextContent);
            Assert.DoesNotContain("The selected run is unavailable.", reopened.Markup);
            Assert.Null(Services.GetRequiredService<AgentWorkbenchSessionState>().LastRunId);
            Assert.EndsWith($"/agent-workbench?run={runId}", Assert.Single(destinations));
        });
    }

    private string DraftDirectory => Services.GetRequiredService<TestDraftDirectory>().Path;
    private Guid DraftId => Services.GetRequiredService<AgentWorkbenchSessionState>().DraftId;
    private string DraftFolder => System.IO.Path.Combine(DraftDirectory, AgentRunDraftStorage.DraftFolderName);
    private string DraftPath => PathForDraft(DraftId);

    private string PathForDraft(Guid id) => System.IO.Path.Combine(DraftFolder, $"{id:D}.json");

    private static async Task RestoreDraftFileAtomicallyAsync(string path, string content)
    {
        // Why: A background draft listing deletes a half-written draft as malformed.
        var tempPath = path + ".restore";
        await File.WriteAllTextAsync(tempPath, content);
        File.Move(tempPath, path, overwrite: true);
    }

    private sealed class TestDraftDirectory(string? shared) : IDisposable
    {
        internal string Path { get; } = shared ?? Directory.CreateTempSubdirectory().FullName;

        public void Dispose()
        {
            if (shared is null)
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Wizard_NewScopeWithSavedDraft_OffersResumeWithoutOpeningWizard()
    {
        var page = Render<AgentWorkbench>();
        Assert.DoesNotContain("Resume draft", page.Markup);
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);

        using var reloaded = new AgentWorkbenchPageTests(DraftDirectory);
        var restored = reloaded.Render<AgentWorkbench>();
        restored.WaitForAssertion(() =>
            Assert.Single(restored.FindAll("button[aria-label^='Resume draft: No deck yet · saved ']")));
        Assert.Empty(restored.FindAll(".wizard-navigation"));
        ClickAndWait(FindButton(restored, "Resume draft"));
        Assert.Contains("Step 1 of 4", restored.Markup);
        Assert.Equal("https://archidekt.com/decks/123", restored.Find("input[type=url]").GetAttribute("value"));
        Assert.Contains("Your saved draft was restored.", restored.Markup);
        ClickAndWait(FindButton(restored, "Cancel"));
        Assert.Equal(DraftId, reloaded.DraftId);
        Assert.False(File.Exists(DraftPath));
    }

    [Fact]
    public async Task Wizard_ResumeReviewedDraft_RestoresImportAndBuildsSameRequestWithoutDrafting()
    {
        var originalAgent = Connect(AgentMode.Tune);
        var original = OpenReviewedDraft();
        var saved = await File.ReadAllTextAsync(DraftPath);

        using var reloaded = new AgentWorkbenchPageTests();
        var reloadAgent = reloaded.Connect(AgentMode.Tune);
        Directory.CreateDirectory(reloaded.DraftFolder);
        await File.WriteAllTextAsync(reloaded.PathForDraft(DraftId), saved);
        reloaded.JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var page = reloaded.Render<AgentWorkbench>();
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<AgentRunDraftSnapshot>(saved)!;
        var zone = reloaded.Services.GetRequiredService<TimeProvider>().LocalTimeZone;
        var time = TimeZoneInfo.ConvertTime(snapshot.SavedAtUtc, zone).ToString("yyyy-MM-dd HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);
        page.WaitForAssertion(() => Assert.Equal($"Commander · Trim · saved {time}",
            page.Find(".saved-draft-list li span").TextContent));
        var listRequests = reloadAgent.ListRequests;

        ClickAndWait(FindButton(page, "Resume draft"));

        Assert.Contains("Step 4 of 4", page.Markup);
        Assert.Contains("Your saved draft was restored.", page.Markup);
        Assert.Contains("Commander", page.Markup);
        Assert.Equal(0, reloadAgent.DraftRequests);
        Assert.Equal(0, reloadAgent.InitializeRequests);
        Assert.Equal(listRequests, reloadAgent.ListRequests);
        Assert.Equal(saved, await File.ReadAllTextAsync(reloaded.DraftPath));

        ClickAndWait(FindButton(page, "Back"));
        Assert.DoesNotContain("Your saved draft was restored.", page.Markup);
        ClickAndWait(FindButton(page, "Continue"));
        Assert.Equal(reloaded.DraftPath, Assert.Single(Directory.GetFiles(reloaded.DraftFolder)));
        ClickAndWait(FindButton(page, "Initialize run"));
        ClickAndWait(FindButton(original, "Initialize run"));
        Assert.NotNull(originalAgent.LastInitializeRequest);
        Assert.NotNull(reloadAgent.LastInitializeRequest);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(originalAgent.LastInitializeRequest),
            System.Text.Json.JsonSerializer.Serialize(reloadAgent.LastInitializeRequest));
    }

    [Fact]
    public async Task Wizard_NewRunWithSavedDraft_WritesOnlyAfterFirstChange()
    {
        var savedId = await SeedDraftAsync("old deck");
        var original = await File.ReadAllTextAsync(PathForDraft(savedId));
        var page = Render<AgentWorkbench>();

        ClickAndWait(FindButton(page, "New run"));

        Assert.DoesNotContain("old deck", page.Markup);
        Assert.NotEqual(Guid.Empty, DraftId);
        Assert.NotEqual(savedId, DraftId);
        Assert.False(File.Exists(DraftPath));
        ClickAndWait(FindButton(page, "Cancel"));
        Assert.Single(Directory.GetFiles(DraftFolder));

        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);
        Assert.True(File.Exists(DraftPath));
        Assert.Equal(original, await File.ReadAllTextAsync(PathForDraft(savedId)));
    }

    /// <summary>Checks that returning to the library refreshes drafts changed by another window.</summary>
    [Fact]
    public async Task Library_ReturningFromRun_RefreshesSavedDrafts()
    {
        var clock = UseDeadlineClock();
        var removed = await SeedDraftAsync("old deck");
        var page = Render<AgentWorkbench>();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("button[aria-label^='Resume draft:']")));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-tune");
        page.WaitForAssertion(() => Assert.NotNull(FindButton(page, "Run library")));
        clock.Advance(TimeSpan.FromMinutes(1));
        var replacement = await SeedDraftAsync("new deck");
        var savedAt = clock.GetUtcNow().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        File.Delete(PathForDraft(removed));

        await FindButton(page, "Run library").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.WaitForAssertion(() => Assert.Contains($"saved {savedAt}",
            Assert.Single(page.FindAll("button[aria-label^='Resume draft:']")).GetAttribute("aria-label")));
        await FindButton(page, "Resume draft").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        Assert.Equal(replacement, session.DraftId);
        Assert.Equal("new deck", session.Draft?.Fields.Source);
    }

    /// <summary>Checks that draft row actions request focus after changing the rendered view.</summary>
    [Theory]
    [InlineData("Resume draft")]
    [InlineData("Discard draft")]
    public async Task Library_DraftRowAction_RestoresFocus(string action)
    {
        StubFocusInterop();
        await SeedDraftAsync("saved deck");
        var page = Render<AgentWorkbench>();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("button[aria-label^='Resume draft:']")));

        ClickAndWait(FindButton(page, action));

        page.WaitForAssertion(() => Assert.Single(JSInterop.Invocations["Blazor._internal.domWrapper.focus"]));
    }

    [Fact]
    public async Task Library_DiscardSavedDraft_DeletesOnlySelectedFile()
    {
        var first = await SeedDraftAsync("first");
        var second = await SeedDraftAsync("second");
        var page = Render<AgentWorkbench>();
        page.WaitForAssertion(() => Assert.Collection(page.FindAll("button[aria-label^='Discard draft:']"),
            button => Assert.Contains("draft 1 of 2", button.OuterHtml),
            button => Assert.Contains("draft 2 of 2", button.OuterHtml)));

        var expected = (await Services.GetRequiredService<AgentRunDraftStorage>().ListAsync(default)).Rows[0].Id;
        ClickAndWait(page.Find("button[aria-label^='Discard draft:']"));

        Assert.False(File.Exists(PathForDraft(expected)));
        Assert.True(File.Exists(PathForDraft(expected == first ? second : first)));
        Assert.Single(page.FindAll("button[aria-label^='Resume draft:']"));
        Assert.Empty(page.FindAll(".wizard-navigation"));
    }

    [Fact]
    public async Task Wizard_TwoNewWizards_SaveAndCancelOnlyTheirOwnDrafts()
    {
        var first = Render<AgentWorkbench>();
        ClickAndWait(FindButton(first, "New run"));
        await EditWizardSourceAsync(first);
        var original = await File.ReadAllTextAsync(DraftPath);

        using var otherTab = new AgentWorkbenchPageTests(DraftDirectory);
        var second = otherTab.Render<AgentWorkbench>();
        ClickAndWait(FindButton(second, "New run"));
        await EditWizardSourceAsync(second, "https://archidekt.com/decks/456");

        Assert.NotEqual(DraftId, otherTab.DraftId);
        Assert.Equal(original, await File.ReadAllTextAsync(DraftPath));
        Assert.True(File.Exists(otherTab.DraftPath));
        ClickAndWait(FindButton(second, "Cancel"));
        Assert.False(File.Exists(otherTab.DraftPath));
        Assert.Equal(original, await File.ReadAllTextAsync(DraftPath));
    }

    [Fact]
    public async Task Wizard_TwoWindowsResumeSameDraft_WithholdsStaleSavesUntilResolved()
    {
        var first = Render<AgentWorkbench>();
        ClickAndWait(FindButton(first, "New run"));
        await EditWizardSourceAsync(first);
        using var otherTab = new AgentWorkbenchPageTests(DraftDirectory);
        var second = otherTab.Render<AgentWorkbench>();
        second.WaitForAssertion(() => Assert.Contains("Resume draft", second.Markup));
        ClickAndWait(FindButton(second, "Resume draft"));

        const string firstSource = "https://archidekt.com/decks/456";
        const string secondSource = "https://archidekt.com/decks/789";
        await EditWizardSourceAsync(first, firstSource);
        var otherVersion = await File.ReadAllTextAsync(DraftPath);
        await EditWizardSourceAsync(second, secondSource);
        Assert.Contains("This draft was changed in another window.", second.Markup);
        Assert.Equal(otherVersion, await File.ReadAllTextAsync(DraftPath));

        ClickAndWait(FindButton(second, "Load the other version"));
        Assert.Equal(firstSource, second.Find("input[type=url]").GetAttribute("value"));
        await EditWizardSourceAsync(first, "https://archidekt.com/decks/111");
        await EditWizardSourceAsync(second, secondSource);
        ClickAndWait(FindButton(second, "Keep mine"));
        Assert.DoesNotContain("This draft was changed in another window.", second.Markup);

        var mine = await File.ReadAllTextAsync(DraftPath);
        Assert.Contains(secondSource, mine);
        await EditWizardSourceAsync(first);
        Assert.Contains("This draft was changed in another window.", first.Markup);
        Assert.Equal(mine, await File.ReadAllTextAsync(DraftPath));
    }

    [Fact]
    public async Task Wizard_KeepMineTransfersOwnershipToTheResolvingWindow()
    {
        var first = Render<AgentWorkbench>();
        ClickAndWait(FindButton(first, "New run"));
        await EditWizardSourceAsync(first);
        var id = DraftId;
        using var otherTab = new AgentWorkbenchPageTests(DraftDirectory);
        var second = otherTab.Render<AgentWorkbench>();
        second.WaitForAssertion(() => Assert.Contains("Resume draft", second.Markup));
        ClickAndWait(FindButton(second, "Resume draft"));
        await EditWizardSourceAsync(first, "https://archidekt.com/decks/456");
        await EditWizardSourceAsync(second, "https://archidekt.com/decks/789");

        ClickAndWait(FindButton(second, "Keep mine"));

        var owner = otherTab.Services.GetRequiredService<AgentWorkbenchSessionState>().WizardId;
        var storage = Services.GetRequiredService<AgentRunDraftStorage>();
        var saved = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(id, default));
        Assert.Equal(owner, saved.SavingSessionId);
        await EditWizardSourceAsync(first, "https://archidekt.com/decks/111");
        first.WaitForAssertion(() => Assert.Contains("This draft was changed in another window.", first.Markup));
        Assert.Equal("https://archidekt.com/decks/789",
            Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(id, default)).Fields.Source);
    }

    /// <summary>Checks that Keep mine cannot recreate a draft that another window removed.</summary>
    [Fact]
    public async Task Wizard_KeepMineAfterRemoval_ShowsRemovedNotice()
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);
        using var otherTab = new AgentWorkbenchPageTests(DraftDirectory);
        var second = otherTab.Render<AgentWorkbench>();
        second.WaitForAssertion(() => Assert.Contains("Resume draft", second.Markup));
        ClickAndWait(FindButton(second, "Resume draft"));
        await EditWizardSourceAsync(second, "https://archidekt.com/decks/456");
        await EditWizardSourceAsync(page, "https://archidekt.com/decks/789");
        File.Delete(DraftPath);

        ClickAndWait(FindButton(page, "Keep mine"));

        Assert.Contains("This draft was removed in another window.", page.Markup);
        Assert.False(File.Exists(DraftPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wizard_DraftRemovedElsewhere_ClosesOrRecreatesSameFile(bool keepWorking)
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);
        File.Delete(DraftPath);

        await EditWizardSourceAsync(page, "https://archidekt.com/decks/456");
        Assert.Contains("This draft was removed in another window.", page.Markup);
        Assert.False(File.Exists(DraftPath));

        if (keepWorking)
        {
            var path = DraftPath;
            ClickAndWait(FindButton(page, "Keep working"));
            page.WaitForAssertion(() => Assert.True(File.Exists(path)));
            Assert.Contains("https://archidekt.com/decks/456", await File.ReadAllTextAsync(path));
            await EditWizardSourceAsync(page);
            Assert.Equal(path, DraftPath);
            Assert.Equal(path, Assert.Single(Directory.GetFiles(DraftFolder)));
        }
        else
        {
            ClickAndWait(FindButton(page, "Close"));
            Assert.DoesNotContain("Step 1 of 4", page.Markup);
            Assert.Empty(Directory.GetFiles(DraftFolder));
        }
    }

    [Fact]
    public async Task Wizard_UnansweredDraftChange_BlocksReplacementAndReopensWizard()
    {
        Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        var page = await EditChangedDraftAsync();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        var draftId = session.DraftId;

        await OpenLibraryWithSavedDraftsAsync(page);
        Assert.True(FindButton(page, "New run").HasAttribute("disabled"));
        Assert.True(page.Find("button[aria-label^='Resume draft: No deck yet']").HasAttribute("disabled"));
        Assert.Contains("Your current draft is not saved yet. Reopen it and fix the problem, or cancel it, before opening another.", page.Markup);
        await page.InvokeAsync(() =>
        {
            typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
        });
        Assert.Equal(draftId, session.DraftId);
        Assert.Same(original, session.Draft!.Value.Fields);
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));
        Assert.Equal(draftId, session.DraftId);
        Assert.Same(original, session.Draft!.Value.Fields);
        Assert.False(session.SetupVisible);

        ClickAndWait(FindButton(page, "Reopen draft"));
        Assert.Contains("Step 3 of 4", page.Markup);
        Assert.Same(original, session.Draft!.Value.Fields);
        Assert.Equal("Keep the imported deck.", original.Strategy);
        Assert.Contains("This draft was changed in another window.", page.Markup);
        Assert.NotNull(FindButton(page, "Load the other version"));
        Assert.False(FindButton(page, "Keep mine").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("Keep mine", "Keep the imported deck.")]
    [InlineData("Load the other version", "Use the other version.")]
    public async Task Wizard_AnsweredDraftChange_AllowsNewRun(string resolution, string savedStrategy)
    {
        Connect(AgentMode.Tune);
        var page = await EditChangedDraftAsync();
        var path = DraftPath;

        ClickAndWait(FindButton(page, resolution));

        Assert.DoesNotContain("This draft was changed in another window.", page.Markup);
        Assert.Contains(savedStrategy, await File.ReadAllTextAsync(path));
        await OpenLibraryWithSavedDraftsAsync(page);
        Assert.False(FindButton(page, "New run").HasAttribute("disabled"));
    }

    private async Task<IRenderedComponent<AgentWorkbench>> EditChangedDraftAsync()
    {
        var page = OpenReviewedDraft();
        ClickAndWait(FindButton(page, "Back"));
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var storage = Services.GetRequiredService<AgentRunDraftStorage>();
        var fields = session.Draft!.Value.Fields;
        await storage.SaveAsync(DraftId, Guid.NewGuid(), session.DraftRevision, false, false,
            new AgentRunDraftState { Source = fields.Source, Import = fields.Import, Strategy = "Use the other version." },
            3, default);

        await page.Find("textarea").ChangeAsync(new ChangeEventArgs { Value = "Keep the imported deck." })
            .WaitAsync(WorkbenchLoadTimeout);
        Assert.Contains("This draft was changed in another window.", page.Markup);
        return page;
    }

    [Fact]
    public async Task Wizard_UnansweredDraftRemoval_BlocksReplacementAndReopensWizard()
    {
        Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        var page = await EditRemovedDraftAsync();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;

        await OpenLibraryWithSavedDraftsAsync(page);
        Assert.True(FindButton(page, "New run").HasAttribute("disabled"));
        Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled"));
        await page.InvokeAsync(() =>
        {
            typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
        });
        Assert.Same(original, session.Draft!.Value.Fields);
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));
        Assert.Same(original, session.Draft!.Value.Fields);
        Assert.False(session.SetupVisible);

        ClickAndWait(FindButton(page, "Reopen draft"));
        Assert.Contains("Step 3 of 4", page.Markup);
        Assert.Same(original, session.Draft!.Value.Fields);
        Assert.NotNull(original.Import?.Value);
    }

    [Fact]
    public async Task Wizard_DraftRecreationPending_BlocksLibraryReplacement()
    {
        Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        var page = await EditRemovedDraftAsync();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        var path = DraftPath;
        var gate = Assert.IsType<SemaphoreSlim>(GetPageField("_draftFileOperation").GetValue(page.Instance));
        Task pending = Task.CompletedTask;
        await gate.WaitAsync();
        try
        {
            pending = await StartWizardActionAsync(page, "Keep working");
            Assert.False(pending.IsCompleted);
            Assert.True(session.AllowMissingDraft);
            Assert.False(session.DraftRemovedElsewhere);
            Assert.False(session.DraftSaveFailed);

            await OpenLibraryWithSavedDraftsAsync(page);
            Assert.NotEqual(other, session.DraftId);
            Assert.False(File.Exists(path));
            Assert.True(FindButton(page, "New run").HasAttribute("disabled"));
            Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled"));
            await page.InvokeAsync(() =>
            {
                typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
            });
            Assert.Same(original, session.Draft!.Value.Fields);
            Assert.False(session.SetupVisible);
        }
        finally
        {
            gate.Release();
            await pending.WaitAsync(WorkbenchLoadTimeout);
        }

        Assert.True(File.Exists(path));
    }

    private async Task<IRenderedComponent<AgentWorkbench>> EditRemovedDraftAsync()
    {
        var page = OpenReviewedDraft();
        ClickAndWait(FindButton(page, "Back"));
        File.Delete(DraftPath);

        await page.Find("textarea").ChangeAsync(new ChangeEventArgs { Value = "Keep the imported deck." })
            .WaitAsync(WorkbenchLoadTimeout);
        Assert.Contains("This draft was removed in another window.", page.Markup);
        Assert.False(File.Exists(DraftPath));
        return page;
    }

    private static async Task OpenLibraryWithSavedDraftsAsync(IRenderedComponent<AgentWorkbench> page)
    {
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
        page.Render();
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "LoadSavedDraftAsync"));
        page.Render();
    }

    private async Task<Guid> SeedDraftAsync(string source)
    {
        var id = Guid.NewGuid();
        await Services.GetRequiredService<AgentRunDraftStorage>().SaveAsync(id, Guid.NewGuid(), default, true,
            false, new AgentRunDraftState { Source = source }, 1, default);
        return id;
    }

    [Fact]
    public void InitializeWizard_FailedDelete_BlocksInitializeAndShowsRetryNotice()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenReviewedDraft();
        File.Delete(DraftPath);
        Directory.CreateDirectory(DraftPath);

        ClickAndWait(FindButton(page, "Initialize run"));

        Assert.Equal(0, agent.InitializeRequests);
        Assert.Contains("The saved draft could not be cleared, so the run was not started. Try again.", page.Markup);
        Assert.Contains("Step 4 of 4", page.Markup);
    }

    [Fact]
    public async Task InitializeWizard_NotCreated_DeletesBeforeInitializeAndSavesAgain()
    {
        var agent = Connect(AgentMode.Tune);
        var calls = new List<string>();
        agent.InitializeOverride = (context, _) =>
        {
            calls.Add(File.Exists(DraftPath) ? "initialize with draft" : "initialize after delete");
            return Task.FromResult(new AgentRunInitializationResult(AgentRunInitializationKind.NotCreated, null,
                AgentWorkbenchOutcome.ExecutionFailure, "Not created.", context.OperationId, false));
        };
        var page = OpenReviewedDraft();

        ClickAndWait(FindButton(page, "Initialize run"));

        Assert.Equal("initialize after delete", Assert.Single(calls));
        var saved = await Services.GetRequiredService<AgentRunDraftStorage>().LoadAsync(DraftId, default);
        Assert.Equal(4, Assert.IsType<AgentRunDraftFile>(saved).Step);
        Assert.Contains("Step 4 of 4", page.Markup);
    }

    [Fact]
    public async Task InitializeWizard_DraftRemovedElsewhere_KeepWorkingAllowsInitializeOnce()
    {
        var agent = Connect(AgentMode.Tune);
        var permissionAtInitialize = true;
        agent.InitializeOverride = (context, _) =>
        {
            permissionAtInitialize = Services.GetRequiredService<AgentWorkbenchSessionState>().AllowMissingDraft;
            return Task.FromResult(new AgentRunInitializationResult(AgentRunInitializationKind.NotCreated, null,
                AgentWorkbenchOutcome.Rejected, "Try again.", context.OperationId, false));
        };
        var unrelatedDraft = await SeedDraftAsync("another deck");
        var page = OpenReviewedDraft();
        File.Delete(DraftPath);

        ClickAndWait(FindButton(page, "Initialize run"));

        Assert.Contains("This draft was removed in another window.", page.Markup);
        Assert.Equal(0, agent.InitializeRequests);
        ClickAndWait(FindButton(page, "Keep working"));
        Assert.Equal(0, agent.InitializeRequests);

        ClickAndWait(FindButton(page, "Initialize run"));
        Assert.Equal(1, agent.InitializeRequests);
        Assert.False(permissionAtInitialize);
        Assert.True(File.Exists(DraftPath));
        Assert.True(File.Exists(PathForDraft(unrelatedDraft)));

        File.Delete(DraftPath);
        ClickAndWait(FindButton(page, "Initialize run"));
        Assert.Contains("This draft was removed in another window.", page.Markup);
        Assert.Equal(1, agent.InitializeRequests);
    }

    [Fact]
    public async Task Wizard_KeepWorkingRecreatesOnOnlyOneSave()
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);
        File.Delete(DraftPath);
        await EditWizardSourceAsync(page, "https://archidekt.com/decks/456");
        page.WaitForAssertion(() => Assert.Contains("This draft was removed in another window.", page.Markup));

        ClickAndWait(FindButton(page, "Keep working"));
        await EditWizardSourceAsync(page, "https://archidekt.com/decks/789");
        Assert.True(File.Exists(DraftPath));

        File.Delete(DraftPath);
        await EditWizardSourceAsync(page, "https://archidekt.com/decks/111");
        page.WaitForAssertion(() => Assert.Contains("This draft was removed in another window.", page.Markup));
        Assert.False(File.Exists(DraftPath));
    }

    [Fact]
    public async Task InitializeWizard_ResumedGuidDraftWithDefaultRevision_RequiresConfirmationWhenRemoved()
    {
        var agent = Connect(AgentMode.Tune);
        Directory.CreateDirectory(DraftFolder);
        var path = PathForDraft(Guid.NewGuid());
        var snapshot = AgentRunDraftSnapshot.Capture(new AgentRunDraftState(), 1) with
        {
            Version = 1,
            SavedAtUtc = DateTimeOffset.UnixEpoch
        };
        await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(snapshot));
        var page = Render<AgentWorkbench>();
        page.WaitForAssertion(() => Assert.Contains("Resume draft", page.Markup));
        ClickAndWait(FindButton(page, "Resume draft"));
        File.Delete(path);
        var request = DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests.InitializeRequest();

        await page.InvokeAsync(() => InvokePageTask(page.Instance, "InitializeWizardAsync", request));

        page.WaitForAssertion(() =>
        {
            Assert.True(Services.GetRequiredService<AgentWorkbenchSessionState>().DraftRemovedElsewhere);
            Assert.Equal(0, agent.InitializeRequests);
        });
    }

    [Theory]
    [InlineData("{unreadable draft content", false)]
    [InlineData("{\"Version\":2,\"Step\":1}", false)]
    [InlineData(null, true)]
    public async Task Library_UnreadableGuidDraft_ShowsNoOfferAndLogsOnce(string? content, bool remains)
    {
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(builder => builder.AddProvider(logs));
        Directory.CreateDirectory(DraftFolder);
        var path = PathForDraft(Guid.NewGuid());
        if (content is not null)
        {
            await File.WriteAllTextAsync(path, content);
        }
        else
        {
            await using var file = File.Create(path);
            file.SetLength(AgentRunDraftStorage.MaxFileBytes + 1);
        }

        var page = Render<AgentWorkbench>();
        page.WaitForAssertion(() =>
        {
            Assert.Equal(remains, File.Exists(path));
            var warning = Assert.Single(logs.Logger.Entries, entry => entry.Message.Contains("wizard draft", StringComparison.Ordinal));
            Assert.Equal(LogLevel.Warning, warning.Level);
            Assert.Null(warning.Exception);
            Assert.DoesNotContain("Resume draft", page.Markup);
            Assert.Contains("New run", page.Markup);
        });
        Assert.DoesNotContain(logs.Logger.Entries, entry => entry.Message.Contains("unreadable draft content", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Wizard_FailedSaves_ShowsOneNoticeAndStillAdvances()
    {
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(builder => builder.AddProvider(logs));
        Connect(AgentMode.Tune);
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        Directory.CreateDirectory(DraftPath);

        await EditWizardSourceAsync(page);
        ClickAndWait(FindButton(page, "Draft deck"));
        ClickAndWait(FindButton(page, "Continue"));

        Assert.Contains("Step 2 of 4", page.Markup);
        Assert.Single(page.FindAll("[role=status]"), notice => notice.TextContent == "Your draft could not be saved.");
        Assert.Single(logs.Logger.Entries, entry => entry.Message.Contains("Could not save wizard draft", StringComparison.Ordinal));
        Directory.Delete(DraftPath);
        ClickAndWait(FindButton(page, "Back"));
        Assert.DoesNotContain("Your draft could not be saved.", page.Markup);
        Assert.True(File.Exists(DraftPath));
    }

    /// <summary>Checks that a successful save re-arms logging after a previous save failure.</summary>
    [Fact]
    public async Task Wizard_SuccessfulSave_ResetsWarningLatch()
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        Directory.CreateDirectory(DraftPath);
        await EditWizardSourceAsync(page);
        var latch = GetPageField("_draftSaveFailed");
        Assert.True(Assert.IsType<bool>(latch.GetValue(page.Instance)));

        Directory.Delete(DraftPath);
        await EditWizardSourceAsync(page, "https://archidekt.com/decks/456");

        Assert.False(Assert.IsType<bool>(latch.GetValue(page.Instance)));
        Assert.True(File.Exists(DraftPath));
    }

    [Fact]
    public async Task Dispose_PendingWizardSave_CompletesWithoutThrowing()
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        Task save = Task.CompletedTask;
        await page.InvokeAsync(async () =>
        {
            save = EditWizardSourceAsync(page);
            Assert.False(save.IsCompleted);
            await this.DisposeComponentsOnDispatcherAsync();
        });

        await save;
    }

    private static Task EditWizardSourceAsync(IRenderedComponent<AgentWorkbench> page,
        string source = "https://archidekt.com/decks/123") =>
        page.Find("input[type=url]").TriggerEventAsync("oninput", new ChangeEventArgs
        {
            Value = source
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DraftDeck_CompletionSavesImportWithOrWithoutLivePage(bool disposePage)
    {
        const string keyFile = "/private/owner/workbench-api-key.txt";
        const string privateDir = "/private/owner/workbench-agent";
        Services.Configure<AgentWorkbenchOptions>(options =>
        {
            options.ApiKeyFile = keyFile;
            options.AgentPrivateDir = privateDir;
        });
        var agent = Connect(AgentMode.Tune);
        var completion = new TaskCompletionSource<AgentWorkbenchResult<AgentRunSpecDraft>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.DraftOverride = _ => completion.Task;
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page).WaitAsync(WorkbenchLoadTimeout);

        var pending = await StartWizardActionAsync(page, "Draft deck");
        var beforeCompletion = await File.ReadAllTextAsync(DraftPath);
        if (disposePage)
        {
            await this.DisposeComponentsOnDispatcherAsync();
        }

        var import = AgentRunSetupWizardTests.SuccessfulDraft();
        completion.SetResult(import);
        await pending;

        var draft = Services.GetRequiredService<AgentWorkbenchSessionState>().Draft!.Value.Fields;
        Assert.Same(import, draft.Import);
        var stored = await File.ReadAllTextAsync(DraftPath);
        Assert.NotEqual(beforeCompletion, stored);
        Assert.DoesNotContain(keyFile, stored);
        Assert.DoesNotContain(privateDir, stored);
        var saved = System.Text.Json.JsonSerializer.Deserialize<AgentRunDraftSnapshot>(stored)!;
        Assert.NotNull(saved.ImportedSpec);
    }

    /// <summary>Checks that wizard fields and step survive disposal in the same scope.</summary>
    [Fact]
    public async Task Wizard_ReopenedInSameScope_RestoresFieldsAndStep()
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        Connect(AgentMode.Tune);
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page).WaitAsync(WorkbenchLoadTimeout);
        ClickAndWait(FindButton(page, "Draft deck"));
        ClickAndWait(FindButton(page, "Continue"));
        Assert.Contains("Step 2 of 4", page.Markup);
        await this.DisposeComponentsOnDispatcherAsync();

        var reopened = Render<AgentWorkbench>();

        Assert.Contains("Step 2 of 4", reopened.Markup);
        ClickAndWait(FindButton(reopened, "Back"));
        Assert.Equal("https://archidekt.com/decks/123", reopened.Find("input[type=url]").GetAttribute("value"));
    }

    /// <summary>Checks that Cancel and successful initialization discard the wizard draft.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wizard_CancelOrSuccessfulInitialize_ClearsDraft(bool initialize)
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var agent = initialize ? Connect(AgentMode.Tune) : null;
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page).WaitAsync(WorkbenchLoadTimeout);
        if (initialize)
        {
            ClickAndWait(FindButton(page, "Draft deck"));
            ClickAndWait(FindButton(page, "Continue"));
            page.Find("select").Change("Trim");
            ClickAndWait(FindButton(page, "Continue"));
            ClickAndWait(FindButton(page, "Continue"));
            await FindButton(page, "Initialize run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            Assert.Equal(agent!.RunId.ToString(), Services.GetRequiredService<AgentWorkbenchSessionState>().LastRunId);
            Assert.Null(Services.GetRequiredService<AgentWorkbenchSessionState>().Draft);
            Assert.False(Services.GetRequiredService<AgentWorkbenchSessionState>().SetupVisible);
            Assert.EndsWith($"/agent-workbench?run={agent.RunId}", Services.GetRequiredService<NavigationManager>().Uri);
            Assert.Equal(1, agent.InitializeRequests);
            Assert.Equal(1, agent.StatusRequests);
            page.WaitForElement(".run-library-link", WorkbenchLoadTimeout).Click();
        }
        else
        {
            var cancel = FindButton(page, "Cancel");
            Assert.Contains("btn-outline-secondary", cancel.ClassList);
            ClickAndWait(cancel);
        }

        page.WaitForAssertion(() => Assert.NotNull(page.Find(".run-library")));
        Assert.Null(Services.GetRequiredService<AgentWorkbenchSessionState>().Draft);
        Assert.False(File.Exists(DraftPath));
        await this.DisposeComponentsOnDispatcherAsync();

        var reopened = Render<AgentWorkbench>();
        Assert.NotNull(reopened.Find(".run-library"));
        Assert.Empty(reopened.FindAll(".wizard-navigation"));
    }

    /// <summary>Checks the primary setup action and that the wizard replaces the library.</summary>
    [Fact]
    public void NewRunIsPrimaryAndWizardReplacesLibrary()
    {
        var page = Render<AgentWorkbench>();
        var newRun = FindButton(page, "New run");

        Assert.Contains("btn-primary", newRun.ClassList);
        newRun.Click();

        Assert.Contains("Step 1 of 4", page.Markup);
        Assert.Empty(page.FindAll(".run-library"));
    }

    /// <summary>Checks that two Studio service scopes do not share session memory.</summary>
    [Fact]
    public void FreshScopeHasNoRememberedRunOrDraft()
    {
        var services = new ServiceCollection();
        services.AddAgentWorkbench();
        using var provider = services.BuildServiceProvider();
        using var firstScope = provider.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<AgentWorkbenchSessionState>();
        first.LastRunId = "sample-tune";
        first.Draft = (new AgentRunDraftState(), 2);
        Assert.Same(first, firstScope.ServiceProvider.GetRequiredService<AgentWorkbenchSessionState>());

        using var secondScope = provider.CreateScope();
        var second = secondScope.ServiceProvider.GetRequiredService<AgentWorkbenchSessionState>();

        Assert.Null(second.LastRunId);
        Assert.Null(second.Draft);
    }

    /// <summary>Checks that the dock's selected class matches the pressed button as selection changes.</summary>
    [Fact]
    public void DockSelectedClassFollowsPressedView()
    {
        var page = OpenRun("sample-tune");
        var initial = Assert.Single(page.FindAll(".stage-dock .dock-selected"));
        Assert.Equal("true", initial.GetAttribute("aria-pressed"));
        Assert.Contains("dock-selected", FindProposalsButton(page).ClassList);

        ClickAndWait(FindButton(page, "History"));

        var selected = Assert.Single(page.FindAll(".stage-dock .dock-selected"));
        Assert.Equal("true", selected.GetAttribute("aria-pressed"));
        Assert.Equal("History", selected.TextContent.Trim());
        Assert.DoesNotContain("dock-selected", FindProposalsButton(page).ClassList);
    }

    [Fact]
    public async Task DraftDeck_NotConnected_KeepsSourceAndBlocksContinue()
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        const string url = "https://archidekt.com/decks/123";
        await page.Find("input[type=url]").TriggerEventAsync("oninput", new ChangeEventArgs { Value = url })
            .WaitAsync(WorkbenchLoadTimeout);
        ClickAndWait(FindButton(page, "Draft deck"));

        Assert.Contains("Step 1 of 4", page.Markup);
        Assert.Contains("not connected", page.Find("[role='alert']").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Check the deck source and select Draft deck again.", page.Markup);
        Assert.Equal(url, page.Find("input[type=url]").GetAttribute("value"));
        AssertHint(page, "Continue");
    }

    /// <summary>Checks that a newly initialized run exposes its launch command.</summary>
    [Fact]
    public async Task InitializeRun_CreatedActiveRun_ShowsLaunchCommand()
    {
        var agent = Connect(AgentMode.Tune);
        Services.Configure<AgentWorkbenchOptions>(options => options.AgentPrivateDir = "/home/owner/private");
        var page = OpenReviewedDraft();

        await FindButton(page, "Initialize run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var launch = page.WaitForElement(".run-launch-block", WorkbenchLoadTimeout);
        Assert.Equal("Launch the agent", launch.QuerySelector("h2")!.TextContent);
        var command = launch.QuerySelector("pre[aria-label='Launch command']")!.TextContent;
        Assert.StartsWith("MTG_DATA_DIR='/mnt/c/fake-runs' ", command);
        Assert.EndsWith($"launch.sh {agent.RunId:D} --private-dir '/home/owner/private'", command);
        Assert.Equal(1, agent.StatusRequests);
        Assert.Empty(page.FindAll(".run-limit-banner"));
    }

    [Fact]
    public async Task InitializeRun_AgentRecordsFirstAction_RefreshesOpenRun()
    {
        using var run = new FirstActionRun(Services);
        var agent = Connect(AgentMode.Tune);
        agent.RunId = run.State.RunId;
        agent.Deadline = run.State.RunSpec.Authorization.Budget.Deadline;
        var page = OpenReviewedDraft();

        await FindButton(page, "Initialize run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.WaitForAssertion(() => Assert.Equal(WaitingForAction, WaitingLine(page).TextContent));
        Assert.Equal(1, agent.StatusRequests);
        await StopFeedPollerAsync(page);
        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(5)));
        await run.Clock.WaitForTimerAsync(TimeSpan.FromSeconds(5), count: 2).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, agent.StatusRequests);

        run.RecordAction();
        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(5)));

        page.WaitForAssertion(() =>
        {
            Assert.Equal(ActionDetected, WaitingLine(page).TextContent);
            Assert.Equal(2, agent.StatusRequests);
        });
        Assert.True(page.Find("details.run-launch-block").HasAttribute("open"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstActionPoll_RecordedAction_RefreshesStatusOnceAndStops(bool refreshFails)
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: 0);
        var page = OpenRun(run.State.RunId.ToString());
        await StopFeedPollerAsync(page);
        Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
        Assert.Empty(JSInterop.Invocations["Blazor._internal.domWrapper.focus"]);

        var pollInterval = TimeSpan.FromSeconds(5);
        var initialReads = run.StateReads;
        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(4)));
        Assert.Equal(initialReads, run.StateReads);
        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(1)));
        await run.Clock.WaitForTimerAsync(pollInterval, count: 2).WaitAsync(pollInterval);
        Assert.Equal(initialReads + 1, run.StateReads);
        Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
        Assert.Single(run.Runner.Invocations);

        var statePath = StatePath(run.Root, run.State.RunId);
        var original = File.ReadAllBytes(statePath);
        File.WriteAllText(statePath, "garbage");
        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(5)));
        await run.Clock.WaitForTimerAsync(pollInterval, count: 3).WaitAsync(pollInterval);
        page.WaitForAssertion(() => Assert.Equal("Studio could not read the run. It will try again.", WaitingLine(page).TextContent));
        Assert.Single(run.Runner.Invocations);

        File.WriteAllBytes(statePath, original);
        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(5)));
        await run.Clock.WaitForTimerAsync(pollInterval, count: 4).WaitAsync(pollInterval);
        page.WaitForAssertion(() => Assert.Equal(WaitingForAction, WaitingLine(page).TextContent));
        Assert.Single(run.Runner.Invocations);

        run.RecordAction();
        if (refreshFails)
        {
            run.Runner.Enqueue(CliResult(AgentCliCompletion.Exited, 1));
        }
        else
        {
            run.QueueStatus(used: 1);
        }

        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(5)));
        page.WaitForAssertion(() =>
        {
            Assert.Equal(ActionDetected, WaitingLine(page).TextContent);
            if (refreshFails)
            {
                Assert.Contains("the latest read failed", page.Markup);
                Assert.DoesNotContain("Observations 1 / 1", page.Find(".run-health").TextContent);
            }
            else
            {
                Assert.Contains("Observations 1 / 1", page.Find(".run-health").TextContent);
            }
        });
        Assert.True(page.Find("details.run-launch-block").HasAttribute("open"));
        Assert.Equal(2, run.Runner.Invocations.Count);
        Assert.All(run.Runner.Invocations, invocation => Assert.Contains("status", invocation.Arguments));
        Assert.Empty(JSInterop.Invocations["Blazor._internal.domWrapper.focus"]);

        var detectedReads = run.StateReads;
        Assert.False(run.Clock.IsTimerArmedAt(run.Clock.GetUtcNow().AddSeconds(5)));
        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(10)));
        Assert.Equal(detectedReads, run.StateReads);
        Assert.Equal(2, run.Runner.Invocations.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenRun_ActionRecordedBeforeFirstCheck_ClosesCommandAndRefreshesOnlyMissingCounters(bool statusHasAction)
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: statusHasAction ? 1 : 0);
        if (statusHasAction)
        {
            run.RecordAction();
        }
        else
        {
            run.BeforeStateRead = reads =>
            {
                if (reads == 2)
                {
                    run.RecordAction();
                }
            };
            run.QueueStatus(used: 1);
        }

        var page = OpenRun(run.State.RunId.ToString());

        Assert.Equal(ActionDetected, WaitingLine(page).TextContent);
        Assert.False(page.Find("details.run-launch-block").HasAttribute("open"));
        Assert.Equal("Launch command", page.Find("details.run-launch-block > summary").TextContent);
        Assert.Contains("Observations 1 / 1", page.Find(".run-health").TextContent);
        Assert.Equal(statusHasAction ? 1 : 2, run.Runner.Invocations.Count);
        Assert.False(run.Clock.IsTimerArmedAt(run.Clock.GetUtcNow().AddSeconds(5)));
    }

    [Theory]
    [InlineData("deadline")]
    [InlineData("switch")]
    [InlineData("library")]
    [InlineData("dispose")]
    public async Task FirstActionPoll_RunLeavesWaiting_DisarmsTimer(string exit)
    {
        using var run = new FirstActionRun(Services);
        var now = run.Clock.GetUtcNow();
        run.QueueStatus(used: 0, deadline: now.AddSeconds(3));
        var page = OpenRun(run.State.RunId.ToString());
        await StopFeedPollerAsync(page);
        var oldDue = now.AddSeconds(5);
        Assert.True(run.Clock.IsTimerArmedAt(oldDue));

        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(1)));
        switch (exit)
        {
            case "deadline":
                Assert.True(run.Clock.IsTimerArmedAt(now.AddSeconds(3)));
                await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(2)));
                Assert.NotEmpty(page.FindAll(".run-limit-banner"));
                break;
            case "switch":
                var next = CreateRun(run.Store, run.Clock, Guid.NewGuid());
                run.QueueStatus(used: 0, state: next);
                await page.InvokeAsync(() => Services.GetRequiredService<NavigationManager>()
                    .NavigateTo($"/agent-workbench?run={next.RunId}"));
                page.WaitForAssertion(() => Assert.True(run.Clock.IsTimerArmedAt(now.AddSeconds(6))));
                break;
            case "library":
                await FindButton(page, "Run library").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
                Assert.NotEmpty(page.FindAll("#run-library-heading"));
                break;
            case "dispose":
                await page.InvokeAsync(() => page.Instance.Dispose());
                break;
        }

        Assert.False(run.Clock.IsTimerArmedAt(oldDue));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PollFirstActionAsync_PageDisposed_SkipsDispatchOrStateRead(bool disposeBeforeDispatch)
    {
        using var run = new FirstActionRun(Services);
        var logger = new FakeLogger<AgentWorkbench>();
        Services.AddSingleton<ILogger<AgentWorkbench>>(logger);
        run.QueueStatus(used: 0);
        var page = OpenRun(run.State.RunId.ToString());
        var component = page.Instance;
        var versionField = GetPageField("_firstActionVersion");
        var version = (int)versionField.GetValue(component)!;
        Assert.True(run.Clock.IsTimerArmedAt(run.Clock.GetUtcNow().AddSeconds(5)));

        var reads = run.StateReads;
        var logs = logger.Entries.Count;
        var renders = page.RenderCount;
        Task callback = Task.CompletedTask;
        var completedWhileRendererBusy = false;

        await page.InvokeAsync(() =>
        {
            if (disposeBeforeDispatch)
            {
                component.Dispose();
            }

            // Keep the renderer busy while starting the callback with the armed timer's version.
            callback = Task.Run<Task>(() => InvokePageTask(component, "PollFirstActionAsync", version))
                .GetAwaiter().GetResult();
            completedWhileRendererBusy = callback.IsCompletedSuccessfully;

            if (!disposeBeforeDispatch)
            {
                component.Dispose();
            }

            // Isolate the disposal checks from the version change caused by disarming the timer.
            versionField.SetValue(component, version);
        });

        await callback.WaitAsync(FirstActionTestTimeout);
        Assert.Equal(disposeBeforeDispatch, completedWhileRendererBusy);
        Assert.Equal(reads, run.StateReads);
        Assert.Equal(logs, logger.Entries.Count);
        Assert.Equal(renders, page.RenderCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AgentWorkbenchRunState.Finalized)]
    [InlineData(AgentWorkbenchRunState.BudgetExhausted)]
    public void FirstActionPoll_IneligibleRun_DoesNotArmTimer(AgentWorkbenchRunState? state)
    {
        var clock = UseDeadlineClock();
        var runId = "sample-tune";
        if (state is { } reported)
        {
            var agent = Connect(AgentMode.Tune);
            agent.Deadline = clock.GetUtcNow().AddMinutes(10);
            agent.ReportedState = reported;
            runId = agent.RunId.ToString();
        }

        var page = OpenRun(runId);

        Assert.Empty(page.FindAll(".run-launch-waiting"));
        Assert.False(clock.IsTimerArmedAt(clock.GetUtcNow().AddSeconds(5)));
    }

    [Fact]
    public void FirstActionPoll_DeadlineAlreadyPassed_ShowsBannerWithoutArmingPoll()
    {
        using var run = new FirstActionRun(Services);
        var now = run.Clock.GetUtcNow();
        run.QueueStatus(used: 0, deadline: now.AddSeconds(-1));

        var page = OpenRun(run.State.RunId.ToString());

        Assert.Equal("Deadline passed", page.Find(".run-limit-banner h2").TextContent);
        Assert.Empty(page.FindAll(".run-launch-waiting"));
        Assert.False(run.Clock.IsTimerArmedAt(now.AddSeconds(5)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstActionPoll_ReadInFlight_ClickCompletesAndLateResultIsIgnored(bool dispose)
    {
        using var run = new FirstActionRun(Services);
        var now = run.Clock.GetUtcNow();
        run.QueueStatus(used: 0);
        var page = OpenRun(run.State.RunId.ToString());
        await StopFeedPollerAsync(page);
        run.RecordAction();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pollRead = run.StateReads + 1;
        var timeout = TimeSpan.FromSeconds(5);
        run.BeforeStateRead = reads =>
        {
            if (reads == pollRead)
            {
                started.SetResult();
                release.Task.WaitAsync(timeout).GetAwaiter().GetResult();
            }
        };
        var component = page.Instance;
        var timer = (ITimer)GetPageField("_firstActionTimer").GetValue(component)!;
        var version = (int)GetPageField("_firstActionVersion").GetValue(component)!;
        await page.InvokeAsync(() =>
        {
            // Consume the one-shot schedule and keep the callback task so its continuation can be awaited.
            timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            run.Clock.Advance(TimeSpan.FromSeconds(5));
        });
        var poll = InvokePageTask(component, "PollFirstActionAsync", version);
        try
        {
            await started.Task.WaitAsync(timeout);

            await FindButton(page, "Activity").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs())
                .WaitAsync(timeout);
            Assert.Equal("Activity", page.Find("#workbench-stage h2").TextContent);
            await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(5))).WaitAsync(timeout);
            Assert.Equal(pollRead, run.StateReads);
            Assert.Single(run.Runner.Invocations);
            Assert.False(run.Clock.IsTimerArmedAt(now.AddSeconds(15)));

            if (dispose)
            {
                await page.InvokeAsync(() =>
                {
                    component.Dispose();
                    // Keep the version equal so the post-read disposal check must reject the result.
                    GetPageField("_firstActionVersion").SetValue(component, version);
                });
            }
            else
            {
                var next = CreateRun(run.Store, run.Clock, Guid.NewGuid());
                run.QueueStatus(used: 0, state: next);
                await page.InvokeAsync(() => Services.GetRequiredService<NavigationManager>()
                    .NavigateTo($"/agent-workbench?run={next.RunId}")).WaitAsync(timeout);
                page.WaitForAssertion(() =>
                {
                    Assert.Equal(next.RunId.ToString("D"), page.FindComponent<RunLaunchBlock>().Instance.RunId);
                    Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
                });
                Assert.False(poll.IsCompleted);
            }
        }
        finally
        {
            release.TrySetResult();
        }

        await poll.WaitAsync(timeout);
        if (dispose)
        {
            Assert.Equal(WaitingForAction, GetPageField("_firstActionStatus").GetValue(component));
            await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(5))).WaitAsync(timeout);
            Assert.Equal("Activity", page.Find("#workbench-stage h2").TextContent);
            Assert.Single(run.Runner.Invocations);
            Assert.False(run.Clock.IsTimerArmedAt(now.AddSeconds(20)));
        }
        else
        {
            page.WaitForAssertion(() => Assert.Equal(WaitingForAction, WaitingLine(page).TextContent));
            Assert.True(run.Clock.IsTimerArmedAt(now.AddSeconds(15)));
            Assert.Equal(2, run.Runner.Invocations.Count);
        }

        Assert.DoesNotContain(ActionDetected, page.Markup);
    }

    [Fact]
    public async Task PollFirstActionAsync_SameRunReloaded_IgnoresLateResult()
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: 0);
        var runId = run.State.RunId.ToString();
        var page = OpenRun(runId);
        var component = page.Instance;
        var version = (int)GetPageField("_firstActionVersion").GetValue(component)!;
        using var held = run.HoldStateRead(1);

        var poll = InvokePageTask(component, "PollFirstActionAsync", version);
        try
        {
            await held.Started;
            run.QueueStatus(used: 0);
            await page.InvokeAsync(() => InvokePageTask(component, "LoadAsync", true)).WaitAsync(FirstActionTestTimeout);
            // Invoking LoadAsync directly bypasses the lifecycle render after it completes.
            page.Render();
            Assert.Equal(runId, page.FindComponent<RunLaunchBlock>().Instance.RunId);
            Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
            Assert.False(poll.IsCompleted);
            Assert.Equal(2, run.Runner.Invocations.Count);

            run.RecordAction();
            run.QueueStatus(used: 1);
        }
        finally
        {
            held.Dispose();
        }

        await poll.WaitAsync(FirstActionTestTimeout);
        Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
        Assert.DoesNotContain(ActionDetected, page.Markup);
        Assert.Equal(2, run.Runner.Invocations.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstActionRead_LoadOrCommandRefresh_ProcessesClickBeforeApplyingResult(bool afterCommand)
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: 1);
        var page = afterCommand ? OpenRun(run.State.RunId.ToString()) : Render<AgentWorkbench>();
        // Loading reads state for status, revision history, revision detail, and proposals before checking for a first action.
        var heldRead = run.StateReads + (afterCommand ? 1 : 5);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(5);
        run.BeforeStateRead = reads =>
        {
            if (reads == heldRead)
            {
                started.SetResult();
                release.Task.WaitAsync(timeout + timeout).GetAwaiter().GetResult();
            }
        };

        var reading = Task.Run(() => page.InvokeAsync(() =>
        {
            if (afterCommand)
            {
                // Exercise the post-command read when no poll is scheduled.
                var component = page.Instance;
                typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(component, null);
                return InvokePageTask(component, "ShowResultAsync",
                    (Func<CancellationToken, Task<string>>)(_ => Task.FromResult("Command completed.")));
            }

            Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.State.RunId}");
            return Task.CompletedTask;
        }));

        try
        {
            await started.Task.WaitAsync(timeout);
            await page.InvokeAsync(() => FindButton(page, "Activity")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs())).WaitAsync(timeout);
            Assert.Equal("Activity", page.Find("#workbench-stage h2").TextContent);
            Assert.DoesNotContain(ActionDetected, page.Markup);
            run.RecordAction();
        }
        finally
        {
            release.TrySetResult();
        }

        await reading.WaitAsync(timeout);
        if (afterCommand)
        {
            // Reflection invokes the handler directly, so trigger a render through a real event.
            await FindButton(page, "Chat").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        }

        page.WaitForAssertion(() => Assert.Equal(ActionDetected, WaitingLine(page).TextContent));
    }

    [Theory]
    [InlineData(false, "_disposed")]
    [InlineData(false, "_firstActionVersion")]
    [InlineData(false, "_snapshot")]
    [InlineData(true, "_disposed")]
    [InlineData(true, "_firstActionVersion")]
    [InlineData(true, "_snapshot")]
    public async Task FirstActionRead_LoadOrCommandBecomesStale_IgnoresLateResult(bool afterCommand, string guard)
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: 1);
        var runId = run.State.RunId;
        var page = afterCommand ? OpenRun(runId.ToString()) : Render<AgentWorkbench>();
        var component = page.Instance;
        var snapshotField = GetPageField("_snapshot");
        var versionField = GetPageField("_firstActionVersion");
        var previousRefresh = component.CompletionRefresh;
        using var held = run.HoldStateRead(afterCommand ? 1 : 5);
        var reading = Task.Run(() => page.InvokeAsync(() =>
        {
            if (afterCommand)
            {
                typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(component, null);
                return InvokePageTask(component, "ShowResultAsync",
                    (Func<CancellationToken, Task<string>>)(_ => Task.FromResult("Command completed.")));
            }

            return LoadRunAsync(runId);
        }));

        int invocationsBeforeRelease;
        try
        {
            await held.Started;
            await page.InvokeAsync(async () =>
            {
                var snapshot = snapshotField.GetValue(component);
                var version = versionField.GetValue(component);
                if (!afterCommand)
                {
                    // A pending completion makes continuing past the load guard observable.
                    var subscription = GetPageField("_runCompletion").GetValue(component)!;
                    subscription.GetType().GetProperty("Pending")!.SetValue(subscription, true);
                }

                if (guard == "_disposed")
                {
                    component.Dispose();
                }
                else
                {
                    var next = CreateRun(run.Store, run.Clock, Guid.NewGuid());
                    run.QueueStatus(used: 0, state: next);
                    await LoadRunAsync(next.RunId);
                    var current = Assert.IsType<DeckFlow.Studio.Models.Agent.AgentWorkbenchSnapshot>(snapshotField.GetValue(component));
                    Assert.Equal(next.RunId.ToString(), current.Run.RunId);
                    Assert.Equal(WaitingForAction, GetPageField("_firstActionStatus").GetValue(component));
                    if (!afterCommand)
                    {
                        run.QueueStatus(used: 1);
                    }
                }

                // Neutralize the other predicates changed by disposal or navigation.
                if (guard != "_firstActionVersion")
                {
                    versionField.SetValue(component, version);
                }

                if (guard == "_firstActionVersion")
                {
                    snapshotField.SetValue(component, snapshot);
                }

                run.RecordAction();
            }).WaitAsync(FirstActionTestTimeout);
            invocationsBeforeRelease = run.Runner.Invocations.Count;
        }
        finally
        {
            held.Dispose();
        }

        await reading.WaitAsync(FirstActionTestTimeout);
        Assert.Equal(guard == "_disposed" && !afterCommand ? null : WaitingForAction,
            GetPageField("_firstActionStatus").GetValue(component));
        Assert.Equal(invocationsBeforeRelease, run.Runner.Invocations.Count);
        Assert.Same(previousRefresh, component.CompletionRefresh);

        Task LoadRunAsync(Guid id)
        {
            typeof(AgentWorkbench).GetProperty(nameof(AgentWorkbench.RunId))!.SetValue(component, id.ToString());
            return InvokePageTask(component, "LoadAsync", false);
        }
    }

    [Fact]
    public async Task LoadAsync_SnapshotArrivesAsynchronously_RendersRunBeforeFirstActionReadCompletes()
    {
        using var run = new FirstActionRun(Services);
        var status = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        run.Runner.Enqueue(status.Task);
        using var held = run.HoldStateRead(5);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.State.RunId}");
        var page = Render<AgentWorkbench>();
        Assert.Contains("Loading workbench…", page.Markup);

        try
        {
            status.SetResult(run.Status(used: 0));
            await held.Started;
            page.WaitForAssertion(() =>
                Assert.Equal(run.State.RunId.ToString(), page.FindComponent<RunLaunchBlock>().Instance.RunId));
        }
        finally
        {
            held.Dispose();
        }

        page.WaitForAssertion(() => Assert.Equal(WaitingForAction, WaitingLine(page).TextContent));
    }

    [Fact]
    public async Task RefreshOnCompletionAsync_FirstActionReadPending_ProcessesClickBeforeReadCompletes()
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: 0);
        var runId = run.State.RunId;
        var page = OpenRun(runId.ToString());
        run.QueueStatus(used: 0);
        using var reservation = Services.GetRequiredService<AgentCliInFlightRegistry>()
            .TryBegin(new(Guid.NewGuid(), runId, "propose", run.Clock.GetUtcNow()), out _)!;
        using var held = run.HoldStateRead(5);
        var notify = Task.Run(() => page.InvokeAsync(reservation.Dispose));

        try
        {
            await held.Started;
            await page.InvokeAsync(() => FindButton(page, "Activity")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs())).WaitAsync(FirstActionTestTimeout);
            Assert.Equal("Activity", page.Find("#workbench-stage h2").TextContent);
            Assert.False(page.Instance.CompletionRefresh.IsCompleted);
        }
        finally
        {
            held.Dispose();
        }

        await notify.WaitAsync(FirstActionTestTimeout);
        await page.Instance.CompletionRefresh.WaitAsync(FirstActionTestTimeout);
    }

    [Fact]
    public async Task FirstActionPoll_StateReadThrows_LogsWarningAndRetries()
    {
        ComponentFactories.AddStub<RunHeader>();
        var readerClock = new ManualAgentTimeProvider();
        using var run = new FirstActionRun(Services, readerClock);
        var logger = new FakeLogger<AgentWorkbench>();
        Services.AddSingleton<ILogger<AgentWorkbench>>(logger);
        run.QueueStatus(used: 0);
        var page = OpenRun(run.State.RunId.ToString());
        await StopFeedPollerAsync(page);
        var pollInterval = TimeSpan.FromSeconds(5);
        var initialStateReads = run.StateReads;
        readerClock.OnReadUtcNow = () => throw new InvalidOperationException("State read failed.");

        try
        {
            await page.InvokeAsync(() => run.Clock.Advance(pollInterval));
            await run.Clock.WaitForTimerAsync(pollInterval, count: 2).WaitAsync(pollInterval);
            await page.InvokeAsync(() =>
            {
                Assert.Equal("Studio could not read the run. It will try again.", WaitingLine(page).TextContent);
                Assert.Contains((LogLevel.Warning, "First-action read failed with InvalidOperationException."), logger.Entries);
                Assert.True(run.Clock.IsTimerArmedAt(run.Clock.GetUtcNow() + pollInterval));
            });
        }
        finally
        {
            readerClock.OnReadUtcNow = null;
        }

        await page.InvokeAsync(() => run.Clock.Advance(pollInterval));
        await run.Clock.WaitForTimerAsync(pollInterval, count: 3).WaitAsync(pollInterval);
        await page.InvokeAsync(() =>
        {
            Assert.Equal(initialStateReads + 1, run.StateReads);
            Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PollFirstActionAsync_CallbackThrows_SuppressesExceptionOnlyAfterDisposal(bool canceled, bool dispose)
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: 0);
        var page = OpenRun(run.State.RunId.ToString());
        var component = page.Instance;
        var version = (int)GetPageField("_firstActionVersion").GetValue(component)!;
        Exception expected = canceled ? new OperationCanceledException() : new ObjectDisposedException("poll");
        run.Clock.OnReadUtcNow = () =>
        {
            if (dispose)
            {
                component.Dispose();
            }

            throw expected;
        };

        try
        {
            var actual = await Record.ExceptionAsync(() => InvokePageTask(component, "PollFirstActionAsync", version));
            if (dispose)
            {
                Assert.Null(actual);
            }
            else if (canceled)
            {
                Assert.IsAssignableFrom<OperationCanceledException>(actual);
            }
            else
            {
                Assert.Same(expected, actual);
            }
        }
        finally
        {
            run.Clock.OnReadUtcNow = null;
        }
    }

    private const string WaitingForAction = "Waiting for the agent's first recorded action.";
    private const string ActionDetected = "The agent recorded its first action.";

    private static AngleSharp.Dom.IElement WaitingLine(IRenderedComponent<AgentWorkbench> page) =>
        page.Find(".run-launch-waiting[role='status']");

    private static readonly TimeSpan FirstActionTestTimeout = TimeSpan.FromSeconds(5);

    private sealed class HeldStateRead : IDisposable
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Started => _started.Task.WaitAsync(FirstActionTestTimeout);

        internal void Hold()
        {
            _started.SetResult();
            _release.Task.WaitAsync(FirstActionTestTimeout + FirstActionTestTimeout).GetAwaiter().GetResult();
        }

        public void Dispose() => _release.TrySetResult();
    }

    private sealed class FirstActionRun : IDisposable
    {
        internal FirstActionRun(IServiceCollection services, TimeProvider? readerClock = null)
        {
            services.AddStoreBackedAgentWorkbench(Root);
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IAgentCliRunner>(Runner);
            services.AddSingleton(provider => new AgentRunStoreReader(Root,
                provider.GetRequiredService<IAgentRunRootProbe>(), readerClock ?? Clock, ReadBytes, retryCount: 0));
            // Resolve the same root probe implementation without freezing the page's registrations.
            using var provider = services.BuildServiceProvider();
            Store = new AgentRunStore(Root, provider.GetRequiredService<IAgentRunRootProbe>(), Clock, retryCount: 0);
            State = CreateRun(Store, Clock, Guid.NewGuid());
        }

        internal string Root { get; } = Directory.CreateTempSubdirectory().FullName;
        internal ManualAgentTimeProvider Clock { get; } = new() { Zone = TimeZoneInfo.Utc };
        internal FakeAgentCliRunner Runner { get; } = new();
        internal AgentRunStore Store { get; }
        internal AgentRunState State { get; }
        internal int StateReads { get; private set; }
        internal Action<int>? BeforeStateRead { get; set; }

        internal void RecordAction() =>
            Assert.Null(Store.Reserve(State.RunId.ToString(), AgentOperation.Observe).Error);

        internal HeldStateRead HoldStateRead(int offset)
        {
            var held = new HeldStateRead();
            var target = StateReads + offset;
            BeforeStateRead = read =>
            {
                if (read == target)
                {
                    held.Hold();
                }
            };
            return held;
        }

        internal void QueueStatus(int used, DateTimeOffset? deadline = null, AgentRunState? state = null) =>
            Runner.Enqueue(Status(used, deadline, state));

        internal AgentCliRunResult Status(int used, DateTimeOffset? deadline = null, AgentRunState? state = null)
        {
            state ??= State;
            var reply = JsonNode.Parse(StatusReply(state.RunId, state.CurrentRevisionId))!;
            var status = reply["status"]!;
            status["state"] = "Active";
            status["deadline"] = (deadline ?? state.RunSpec.Authorization.Budget.Deadline).ToString("O");
            status["budget"]!["used"]!["observations"] = used;
            status["budget"]!["remaining"]!["observations"] = 1 - used;
            return CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString());
        }

        private byte[] ReadBytes(string path)
        {
            if (Path.GetFileName(path) == "state.json")
            {
                var read = ++StateReads;
                BeforeStateRead?.Invoke(read);
            }

            return AgentRunStore.ReadSharedBytes(path);
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    [Fact]
    public void Render_SwitchingActiveConnectedRuns_ShowsLaunchCommandAndHealthSummary()
    {
        var agent = Connect(AgentMode.Tune);
        Services.Configure<AgentWorkbenchOptions>(options => options.AgentPrivateDir = "/home/owner/private");
        var firstRunId = agent.RunId;
        var page = OpenRun(firstRunId.ToString());
        const string commandSelector = ".run-launch-block pre[aria-label='Launch command']";

        Assert.Contains(firstRunId.ToString("D"), page.Find(commandSelector).TextContent);
        Assert.Single(page.FindAll(".run-health"));

        agent.RunId = Guid.NewGuid();
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={agent.RunId}");

        page.WaitForAssertion(() =>
        {
            var command = Assert.Single(page.FindAll(commandSelector)).TextContent;
            Assert.Contains(agent.RunId.ToString("D"), command);
            Assert.DoesNotContain(firstRunId.ToString("D"), command);
            Assert.Single(page.FindAll(".run-health"));
        });
    }

    /// <summary>Checks that preview data never offers a launch command.</summary>
    [Fact]
    public void Render_PreviewRun_HidesLaunchBlock()
    {
        var page = OpenRun("sample-tune");

        Assert.Equal("Sample Tune run", page.Find("h1").TextContent.Trim());
        Assert.Empty(page.FindAll(".run-launch-block"));
    }

    /// <summary>Checks that only active runs offer a launch command.</summary>
    [Theory]
    [InlineData(AgentWorkbenchRunState.Finalized)]
    [InlineData(AgentWorkbenchRunState.DeadlineExpired)]
    [InlineData(AgentWorkbenchRunState.BudgetExhausted)]
    public void Render_InactiveConnectedRun_HidesLaunchBlock(AgentWorkbenchRunState state)
    {
        var agent = Connect(AgentMode.Tune);
        agent.ReportedState = state;
        var page = OpenRun(agent.RunId.ToString());

        Assert.NotNull(page.Find("h1"));
        Assert.Equal(1, agent.StatusRequests);
        Assert.Empty(page.FindAll(".run-launch-block"));
    }

    [Fact]
    public async Task InitializeRun_CreatedWithFailedStatus_ShowsLoadFailure()
    {
        var agent = Connect(AgentMode.Tune);
        agent.StatusMissing = true;
        var page = OpenReviewedDraft();

        await FindButton(page, "Initialize run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.EndsWith($"/agent-workbench?run={agent.RunId}", Services.GetRequiredService<NavigationManager>().Uri);
        Assert.Equal("Status missing", page.Find("[role='alert'] p").TextContent);
        Assert.Null(Services.GetRequiredService<AgentWorkbenchSessionState>().Draft);
        Assert.Empty(page.FindAll(".wizard-navigation"));
        Assert.Equal(1, agent.InitializeRequests);
        Assert.Equal(1, agent.StatusRequests);
    }

    [Theory]
    [InlineData(AgentRunInitializationKind.Created)]
    [InlineData(AgentRunInitializationKind.NotCreated)]
    [InlineData(AgentRunInitializationKind.Unknown)]
    public async Task InitializeRun_CompletesAfterDisposal_RestoresOutcome(AgentRunInitializationKind kind)
    {
        var agent = Connect(AgentMode.Tune);
        var completion = new TaskCompletionSource<AgentRunInitializationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken token = default;
        agent.InitializeOverride = (_, cancellationToken) =>
        {
            token = cancellationToken;
            return completion.Task;
        };
        var page = OpenReviewedDraft();
        var navigation = Services.GetRequiredService<NavigationManager>();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = session.Draft!.Value.Fields;
        page.FindAll("input[type=number]")[0].Input("42");
        var pending = await StartWizardActionAsync(page, "Initialize run");
        page.WaitForState(() => agent.InitializeRequests == 1);
        Assert.False(File.Exists(DraftPath));
        Assert.Contains("Initializing the run. This can take a few minutes. Do not start it again.", page.Markup);
        Assert.True(page.Find("fieldset").HasAttribute("disabled"));
        var cancel = FindButton(page, "Cancel");
        Assert.NotNull(cancel.GetAttribute("aria-describedby"));
        Assert.True(cancel.HasAttribute("disabled"));

        await this.DisposeComponentsOnDispatcherAsync();
        navigation.NavigateTo("/");
        completion.SetResult(new(kind, kind == AgentRunInitializationKind.Created ? agent.RunId : null,
            AgentWorkbenchOutcome.ExecutionFailure, "Initialization result.", Guid.NewGuid(), false));
        await pending;

        Assert.False(token.CanBeCanceled);
        Assert.Equal("/", new Uri(navigation.Uri).AbsolutePath);
        navigation.NavigateTo("/agent-workbench");
        var reopened = Render<AgentWorkbench>();

        if (kind == AgentRunInitializationKind.Created)
        {
            Assert.EndsWith($"/agent-workbench?run={agent.RunId}", navigation.Uri);
            Assert.Null(session.Draft);
            Assert.Equal(1, agent.StatusRequests);
        }
        else
        {
            Assert.Same(draft, session.Draft!.Value.Fields);
            Assert.Equal(kind, draft.InitializeResult!.Kind);
            Assert.Contains(kind == AgentRunInitializationKind.Unknown
                ? "Studio does not know whether the run was created." : "Initialization result.",
                reopened.Find("[role='alert']").TextContent);
            Assert.Contains("Step 4 of 4", reopened.Markup);
            Assert.Contains("Review run policy", reopened.Markup);
            Assert.Equal("42", reopened.FindAll("input[type=number]")[0].GetAttribute("value"));
            Assert.Equal(kind == AgentRunInitializationKind.Unknown,
                FindButton(reopened, "Initialize run").HasAttribute("disabled"));

            ClickAndWait(FindButton(reopened, "Cancel"));
            Assert.Null(session.Draft);
            Assert.False(session.SetupVisible);
        }
    }

    [Fact]
    public async Task Library_InitializePending_DisablesDraftSwitchingAndReopensFailedDraft()
    {
        var agent = Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        var completion = new TaskCompletionSource<AgentRunInitializationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.InitializeOverride = (_, _) => completion.Task;
        var original = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = session.Draft!.Value.Fields;
        var pending = await StartWizardActionAsync(original, "Initialize run");
        original.WaitForAssertion(() => Assert.Equal(1, agent.InitializeRequests));
        await this.DisposeComponentsOnDispatcherAsync();
        var page = Render<AgentWorkbench>();
        try
        {
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
            page.Render();
            page.WaitForAssertion(() =>
            {
                Assert.Contains("A run is being created. Wait for it to finish.", page.Markup);
                Assert.True(FindButton(page, "New run").HasAttribute("disabled"));
                Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled"));
            });
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));
            Assert.Same(draft, session.Draft!.Value.Fields);
        }
        finally
        {
            completion.TrySetResult(new(AgentRunInitializationKind.NotCreated, null, AgentWorkbenchOutcome.Rejected,
                "Try again.", Guid.NewGuid(), false));
            await pending;
        }

        page.WaitForAssertion(() => Assert.False(FindButton(page, "New run").HasAttribute("disabled")));
        ClickAndWait(FindButton(page, "New run"));
        Assert.Same(draft, session.Draft!.Value.Fields);
        Assert.True(File.Exists(DraftPath));
    }

    [Fact]
    public async Task InitializeRun_ReturnsWhilePending_DisablesSecondSubmit()
    {
        var agent = Connect(AgentMode.Tune);
        var completion = new TaskCompletionSource<AgentRunInitializationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.InitializeOverride = (_, _) => completion.Task;
        var page = OpenReviewedDraft();
        var pending = await StartWizardActionAsync(page, "Initialize run");
        page.WaitForState(() => agent.InitializeRequests == 1);
        Assert.False(File.Exists(DraftPath));
        await this.DisposeComponentsOnDispatcherAsync();
        var reopened = Render<AgentWorkbench>();

        Assert.True(reopened.Find("fieldset").HasAttribute("disabled"));
        Assert.Contains("Initializing the run. This can take a few minutes. Do not start it again.",
            reopened.FindAll("[role='status']").Select(status => status.TextContent));
        Assert.True(FindButton(reopened, "Initialize run").HasAttribute("disabled"));
        Assert.True(FindButton(reopened, "Cancel").HasAttribute("disabled"));
        Assert.True(FindButton(reopened, "Back").HasAttribute("disabled"));
        Assert.Equal(1, agent.InitializeRequests);

        completion.SetResult(new(AgentRunInitializationKind.Created, agent.RunId,
            AgentWorkbenchOutcome.Succeeded, "Initialized a run.", Guid.NewGuid(), false));
        await pending;
        Assert.Equal(1, agent.StatusRequests);
    }

    [Fact]
    public async Task InitializeRun_ParameterUpdateBeforeCreatedCallback_NavigatesAndLoadsOnce()
    {
        var agent = Connect(AgentMode.Tune);
        var completion = new TaskCompletionSource<AgentRunInitializationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.InitializeOverride = (_, _) => completion.Task;
        var page = OpenReviewedDraft();
        var pending = await StartWizardActionAsync(page, "Initialize run");
        page.WaitForState(() => agent.InitializeRequests == 1);
        await this.DisposeComponentsOnDispatcherAsync();

        var setup = Services.GetRequiredService<AgentRunSetupCoordinator>();
        AgentWorkbench? reopenedInstance = null;
        Task? parameterUpdate = null;
        setup.Changed += RefreshParametersBeforeCreatedCallback;
        var reopened = Render<AgentWorkbench>();
        reopenedInstance = reopened.Instance;
        var navigation = (Bunit.TestDoubles.BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
        var navigationCount = navigation.History.Count;

        completion.SetResult(new(AgentRunInitializationKind.Created, agent.RunId,
            AgentWorkbenchOutcome.Succeeded, "Initialized a run.", Guid.NewGuid(), false));
        await pending.WaitAsync(WorkbenchLoadTimeout);
        Assert.NotNull(parameterUpdate);
        await parameterUpdate.WaitAsync(WorkbenchLoadTimeout);

        Assert.Equal(navigationCount + 1, navigation.History.Count);
        Assert.Equal(agent.RunId.ToString(), reopenedInstance.RunId);
        Assert.Equal(1, agent.StatusRequests);

        void RefreshParametersBeforeCreatedCallback(Guid? runId)
        {
            if (runId is not null)
            {
                setup.Changed -= RefreshParametersBeforeCreatedCallback;
                parameterUpdate = reopenedInstance!.SetParametersAsync(ParameterView.Empty);
            }
        }
    }

    /// <summary>Checks that a queued initialize does not delete its draft after the page is disposed.</summary>
    [Fact]
    public async Task InitializeWizard_DisposedWhileWaitingForDraftFile_PreservesDraft()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenReviewedDraft();
        var gate = Assert.IsType<SemaphoreSlim>(GetPageField("_draftFileOperation").GetValue(page.Instance));
        Task pending = Task.CompletedTask;
        await gate.WaitAsync();
        try
        {
            pending = await StartWizardActionAsync(page, "Initialize run");
            await this.DisposeComponentsOnDispatcherAsync();
        }
        finally
        {
            gate.Release();
            await pending;
        }

        Assert.Equal(0, agent.InitializeRequests);
        Assert.True(File.Exists(DraftPath));
    }

    /// <summary>Checks that ordinary draft operations avoid a disposed page's cancellation source.</summary>
    [Fact]
    public async Task DraftOperations_AfterDisposal_DoNotUsePageCancellationSource()
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);
        var component = page.Instance;
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var revision = session.DraftRevision;
        await this.DisposeComponentsOnDispatcherAsync();

        var save = typeof(AgentWorkbench).GetMethod("SaveWizardDraftAsync", PageMembers, null,
            [typeof(bool), typeof(bool), typeof(bool), typeof(AgentRunDraftState)], null)!;
        await Assert.IsAssignableFrom<Task>(save.Invoke(component, [false, false, true, null]));

        Assert.Equal(revision, session.DraftRevision);
        Assert.False(Assert.IsType<bool>(GetPageField("_draftSaveFailed").GetValue(component)));
        session.SetupVisible = false;
        await InvokePageTask(component, "LoadSavedDraftAsync");
    }

    [Fact]
    public async Task InitializeWizard_InvokedAfterDisposal_DoesNotStart()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenReviewedDraft();
        var component = page.Instance;
        var request = DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests.InitializeRequest();
        await this.DisposeComponentsOnDispatcherAsync();

        await InvokePageTask(component, "InitializeWizardAsync", request);

        Assert.Equal(0, agent.InitializeRequests);
        Assert.True(File.Exists(DraftPath));
    }

    [Fact]
    public async Task Wizard_QueuedEditSurvivesDisposal()
    {
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);
        var path = DraftPath;
        var gate = Assert.IsType<SemaphoreSlim>(GetPageField("_draftFileOperation").GetValue(page.Instance));
        const string source = "https://archidekt.com/decks/987";
        Task pending = Task.CompletedTask;
        await gate.WaitAsync();
        try
        {
            await page.InvokeAsync(() =>
            {
                pending = EditWizardSourceAsync(page, source);
            });
            await this.DisposeComponentsOnDispatcherAsync();
        }
        finally
        {
            gate.Release();
            await pending;
        }

        Assert.Contains(source, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Dispose_RenderedPage_RemovesSetupChangedSubscriber()
    {
        var page = Render<AgentWorkbench>();
        var instance = page.Instance;
        var setup = Services.GetRequiredService<AgentRunSetupCoordinator>();
        var changed = typeof(AgentRunSetupCoordinator).GetField(nameof(AgentRunSetupCoordinator.Changed),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var handlers = (Delegate)changed.GetValue(setup)!;
        Assert.Contains(handlers.GetInvocationList(), handler => ReferenceEquals(handler.Target, instance));

        await this.DisposeComponentsOnDispatcherAsync();

        var remaining = (Delegate?)changed.GetValue(setup);
        Assert.DoesNotContain(remaining?.GetInvocationList() ?? [],
            handler => ReferenceEquals(handler.Target, instance));
    }

    [Fact]
    public void ShowSetup_WithUnavailableRunInUrl_NavigatesToWorkbenchWithoutRun()
    {
        Connect(AgentMode.Tune);
        var page = OpenRun("unavailable-run");
        var navigation = Services.GetRequiredService<NavigationManager>();

        ClickAndWait(FindButton(page, "New run"));

        Assert.EndsWith("/agent-workbench", navigation.Uri);
        Assert.True(Services.GetRequiredService<AgentWorkbenchSessionState>().SetupVisible);
    }

    [Theory]
    [InlineData(AgentRunInitializationKind.Created)]
    [InlineData(AgentRunInitializationKind.Unknown)]
    public async Task InitializeRun_WithUnavailableRunInUrl_NavigatesOnlyWhenCreated(AgentRunInitializationKind kind)
    {
        var agent = Connect(AgentMode.Tune);
        var created = kind == AgentRunInitializationKind.Created;
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            kind, created ? agent.RunId : null,
            created ? AgentWorkbenchOutcome.Succeeded : AgentWorkbenchOutcome.TimedOut,
            "Initialization result.", context.OperationId, false));
        OpenReviewedDraft();
        await this.DisposeComponentsOnDispatcherAsync();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = session.Draft!.Value.Fields;
        const string unavailableRunId = "unavailable-run";
        var page = OpenRun(unavailableRunId);
        var navigation = Services.GetRequiredService<NavigationManager>();
        var originalUri = navigation.Uri;
        Assert.Equal(unavailableRunId, page.Instance.RunId);

        await FindButton(page, "Initialize run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Equal(1, agent.InitializeRequests);
        if (created)
        {
            Assert.EndsWith($"/agent-workbench?run={agent.RunId}", navigation.Uri);
            Assert.Null(session.Draft);
            Assert.Equal(1, agent.StatusRequests);

            var testNavigation = (Bunit.TestDoubles.BunitNavigationManager)navigation;
            var navigationCount = testNavigation.History.Count;
            var setup = Services.GetRequiredService<AgentRunSetupCoordinator>();
            draft.InitializePhase = AgentRunInitializePhase.Unknown;
            session.Draft = (draft, 0);
            await page.InvokeAsync(() => setup.RecordLibraryCheck(true));
            Assert.True(draft.LibraryChecked);
            Assert.Equal(navigationCount, testNavigation.History.Count);
        }
        else
        {
            Assert.Equal(originalUri, navigation.Uri);
            Assert.Same(draft, session.Draft!.Value.Fields);
            Assert.Equal(AgentRunInitializePhase.Unknown, draft.InitializePhase);
        }
    }

    [Fact]
    public async Task InitializeRun_UnknownResult_RefreshesLibraryAndRequiresConfirmation()
    {
        var agent = Connect(AgentMode.Tune);
        agent.RunIsListed = false;
        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench");
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = session.Draft!.Value.Fields;
        var listReads = agent.ListRequests;

        ClickAndWait(FindButton(page, "Initialize run"));
        AssertHint(page, "Initialize run");
        Assert.Contains("Check the run library first.", page.Markup);
        Assert.Contains("It may still be running. Wait, then check", page.Find("[role='alert']").TextContent);
        agent.RunIsListed = true;
        await FindButton(page, "Open run library").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Equal("Connected run", page.Find($".run-library a[href='agent-workbench?run={agent.RunId}']").TextContent);
        Assert.Equal(listReads + 1, agent.ListRequests);
        Assert.False(session.SetupVisible);
        Assert.Same(draft, session.Draft!.Value.Fields);
        ClickAndWait(FindButton(page, "New run"));
        Assert.True(session.SetupVisible);
        Assert.Same(draft, session.Draft!.Value.Fields);
        Assert.Contains("Step 4 of 4", page.Markup);
        Assert.True(FindButton(page, "Initialize run").HasAttribute("disabled"));

        Assert.Contains("It may still be running. Wait, then check", page.Find("[role='alert']").TextContent);
        page.FindAll("input[type=number]")[0].Input("42");
        ClickAndWait(FindButton(page, "Back"));
        ClickAndWait(FindButton(page, "Continue"));
        Assert.True(FindButton(page, "Initialize run").HasAttribute("disabled"));

        page.FindAll("label").Single(label => label.TextContent.Contains("I checked the run library")).QuerySelector("input")!.Change(true);
        Assert.False(FindButton(page, "Initialize run").HasAttribute("disabled"));
        ClickAndWait(FindButton(page, "Initialize run"));

        Assert.Equal(2, agent.InitializeRequests);
        Assert.False(draft.LibraryChecked);
        Assert.True(FindButton(page, "Initialize run").HasAttribute("disabled"));
        Assert.False(page.FindAll("label").Single(label => label.TextContent.Contains("I checked the run library"))
            .QuerySelector("input")!.HasAttribute("checked"));
    }

    /// <summary>Checks that a second submit is refused both before and after the draft file is cleared.</summary>
    [Fact]
    public async Task InitializeWizard_SetsPendingBeforeWaitingForDraftFile()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var gate = Assert.IsType<SemaphoreSlim>(GetPageField("_draftFileOperation").GetValue(page.Instance));
        var completion = new TaskCompletionSource<AgentRunInitializationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.InitializeOverride = (_, _) => completion.Task;
        var request = DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests.InitializeRequest();
        Task SubmitAgainAsync() => page.InvokeAsync(() => InvokePageTask(page.Instance, "InitializeWizardAsync", request));

        Task pending = Task.CompletedTask;
        try
        {
            await gate.WaitAsync();
            try
            {
                pending = await StartWizardActionAsync(page, "Initialize run");
                Assert.Equal(AgentRunInitializePhase.Initializing, session.Draft!.Value.Fields.InitializePhase);
                Assert.True(File.Exists(DraftPath));
                await SubmitAgainAsync();
                Assert.Equal(0, agent.InitializeRequests);
            }
            finally
            {
                gate.Release();
            }

            page.WaitForState(() => agent.InitializeRequests == 1);
            Assert.False(File.Exists(DraftPath));
            await SubmitAgainAsync();
            Assert.Equal(1, agent.InitializeRequests);
        }
        finally
        {
            completion.TrySetResult(new(AgentRunInitializationKind.NotCreated, null, AgentWorkbenchOutcome.Rejected,
                "Run not created.", Guid.NewGuid(), false));
            await pending;
        }

        Assert.True(File.Exists(DraftPath));
    }

    /// <summary>Checks that a refused initialize preserves the reviewed draft without ambiguous-result controls.</summary>
    [Fact]
    public async Task InitializeWizard_AlreadyRunning_KeepsTheDraftWithoutConfirmation()
    {
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.NotCreated, null, AgentWorkbenchOutcome.Rejected,
            "Another run is being created. Try again when it finishes.", context.OperationId, false));
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = session.Draft!.Value.Fields;

        ClickAndWait(FindButton(page, "Initialize run"));

        Assert.Equal(1, agent.InitializeRequests);
        Assert.Same(draft, session.Draft!.Value.Fields);
        Assert.Equal(AgentRunInitializePhase.Failed, draft.InitializePhase);
        Assert.Contains("Another run is being created. Try again when it finishes.", page.Markup);
        Assert.DoesNotContain("I checked the run library", page.Markup);
        Assert.True(File.Exists(DraftPath));
    }

    /// <summary>Checks that discarding a different draft preserves the pending confirmation.</summary>
    [Fact]
    public async Task Library_PendingUnknownDraft_DisablesOtherResumesAndSurvivesDiscard()
    {
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = session.Draft!.Value.Fields;
        await SeedDraftAsync("another deck");

        ClickAndWait(FindButton(page, "Initialize run"));
        ClickAndWait(FindButton(page, "Open run library"));

        page.WaitForAssertion(() => Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled")));
        Assert.Contains("Finish or cancel the draft whose run could not be confirmed before opening another.", page.Markup);
        ClickAndWait(FindButton(page, "Discard draft"));
        Assert.DoesNotContain("Resume draft", page.Markup);
        Assert.Same(draft, session.Draft!.Value.Fields);

        ClickAndWait(FindButton(page, "New run"));
        Assert.Contains("Step 4 of 4", page.Markup);
        Assert.Same(draft, session.Draft!.Value.Fields);
    }

    [Fact]
    public async Task InitializeWizard_Unknown_ResavesOnlyAfterConfirmedEdit()
    {
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = session.Draft!.Value.Fields;
        var path = DraftPath;
        Assert.True(File.Exists(path));

        ClickAndWait(FindButton(page, "Initialize run"));
        Assert.False(File.Exists(path));
        var observations = page.FindAll("input[type=number]")[0];
        await observations.InputAsync(new ChangeEventArgs { Value = "41" });
        Assert.False(File.Exists(path));

        var confirmation = Assert.Single(page.FindAll("label"),
            label => label.TextContent.Contains("I checked the run library")).QuerySelector("input")!;
        await confirmation.ChangeAsync(new ChangeEventArgs { Value = true });
        ClickAndWait(FindButton(page, "Back"));
        ClickAndWait(FindButton(page, "Continue"));
        Assert.False(File.Exists(path));

        await page.FindAll("input[type=number]")[0].InputAsync(new ChangeEventArgs { Value = "42" });
        var saved = await Services.GetRequiredService<AgentRunDraftStorage>().LoadAsync(DraftId, default);
        Assert.Equal("42", Assert.IsType<AgentRunDraftFile>(saved).Fields.ObservationsText);
        Assert.Same(draft, session.Draft!.Value.Fields);

        ClickAndWait(FindButton(page, "Cancel"));
        Assert.False(File.Exists(path));
        Assert.Null(session.Draft);
    }

    [Fact]
    public void Wizard_BlankPrivateFolder_ShowsSetupNoticeBeforeInitialize()
    {
        Services.Configure<AgentWorkbenchOptions>(options => options.AgentPrivateDir = string.Empty);
        Connect(AgentMode.Tune);

        var page = OpenReviewedDraft();

        Assert.Contains("Before you initialize", page.Markup);
        var notice = Assert.Single(page.FindAll("fieldset li"),
            item => item.TextContent.Contains("AgentWorkbench:AgentPrivateDir"));
        Assert.Contains("restart Studio", notice.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(FindButton(page, "Initialize run"));
    }

    [Fact]
    public void Wizard_WhitespacePrivateFolder_ShowsSetupNoticeBeforeInitialize()
    {
        Services.Configure<AgentWorkbenchOptions>(options => options.AgentPrivateDir = "   ");
        Connect(AgentMode.Tune);

        var page = OpenReviewedDraft();

        Assert.Contains("Before you initialize", page.Markup);
        var notice = Assert.Single(page.FindAll("fieldset li"),
            item => item.TextContent.Contains("AgentWorkbench:AgentPrivateDir"));
        Assert.Contains("restart Studio", notice.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(FindButton(page, "Initialize run"));
    }

    [Fact]
    public async Task InitializeWizard_PendingOnSamePage_RejectsCurrentDraftActionsAndAllowsOtherDiscard()
    {
        var agent = Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        var otherPath = PathForDraft(other);
        var completion = new TaskCompletionSource<AgentRunInitializationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.InitializeOverride = (_, _) => completion.Task;
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        var id = DraftId;
        var path = DraftPath;
        var originalFile = await File.ReadAllTextAsync(path);
        var pending = await StartWizardActionAsync(page, "Initialize run");
        try
        {
            page.WaitForAssertion(() => Assert.Equal(1, agent.InitializeRequests));
            var save = typeof(AgentWorkbench).GetMethod("SaveWizardDraftAsync", PageMembers, null, Type.EmptyTypes, null)!;
            await page.InvokeAsync(() => Assert.IsAssignableFrom<Task>(save.Invoke(page.Instance, null)));
            Assert.False(File.Exists(path));
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
            page.Render();
            await page.InvokeAsync(() =>
            {
                typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
            });
            Assert.Same(original, session.Draft!.Value.Fields);
            Assert.False(session.SetupVisible);
            await RestoreDraftFileAtomicallyAsync(path, originalFile);
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "DiscardDraftAsync", id));
            Assert.Equal(originalFile, await File.ReadAllTextAsync(path));
            Assert.Same(original, session.Draft!.Value.Fields);
            File.Delete(path);
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "DiscardDraftAsync", other));
            Assert.False(File.Exists(otherPath));
            page.Render();
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "LoadSavedDraftAsync"));
            Assert.DoesNotContain("Resume draft", page.Markup);
        }
        finally
        {
            completion.TrySetResult(new(AgentRunInitializationKind.NotCreated, null, AgentWorkbenchOutcome.Rejected,
                "Try again.", Guid.NewGuid(), false));
            await pending;
        }

        page.WaitForAssertion(() => Assert.NotNull(FindButton(page, "Resume draft")));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task InitializeWizard_QueuedSaveDoesNotWriteAfterPreparationStarts()
    {
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var revision = session.DraftRevision;
        var save = typeof(AgentWorkbench).GetMethod("SaveWizardDraftAsync", PageMembers, null, Type.EmptyTypes, null)!;
        var gate = Assert.IsType<SemaphoreSlim>(GetPageField("_draftFileOperation").GetValue(page.Instance));
        Task savePending = Task.CompletedTask;
        Task initializePending = Task.CompletedTask;
        await gate.WaitAsync();
        try
        {
            await page.InvokeAsync(() =>
            {
                savePending = Assert.IsAssignableFrom<Task>(save.Invoke(page.Instance, null));
            });
            initializePending = await StartWizardActionAsync(page, "Initialize run");
            page.WaitForAssertion(() =>
                Assert.Equal(AgentRunInitializePhase.Initializing, session.Draft!.Value.Fields.InitializePhase));
        }
        finally
        {
            gate.Release();
            await Task.WhenAll(savePending, initializePending).WaitAsync(WorkbenchLoadTimeout);
        }

        Assert.Equal(revision, session.DraftRevision);
        Assert.Equal(1, agent.InitializeRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeWizard_FailedRecovery_BlocksReplacementAndCanRetryOrCancel(bool cancel)
    {
        var agent = Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        var path = DraftPath;
        agent.InitializeOverride = (context, _) =>
        {
            Directory.CreateDirectory(path);
            return Task.FromResult(new AgentRunInitializationResult(AgentRunInitializationKind.NotCreated, null,
                AgentWorkbenchOutcome.Rejected, "Try again.", context.OperationId, false));
        };

        ClickAndWait(FindButton(page, "Initialize run"));
        page.WaitForAssertion(() => Assert.Contains("Your draft could not be saved.", page.Markup));
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
        page.Render();
        page.WaitForAssertion(() =>
        {
            Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled"));
            Assert.True(FindButton(page, "New run").HasAttribute("disabled"));
            Assert.Contains("Your current draft is not saved yet. Reopen it and fix the problem, or cancel it, before opening another.", page.Markup);
        });
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));
        Assert.Same(original, session.Draft!.Value.Fields);
        ClickAndWait(FindButton(page, "Reopen draft"));

        if (cancel)
        {
            ClickAndWait(FindButton(page, "Cancel"));
            page.WaitForAssertion(() => Assert.False(FindButton(page, "New run").HasAttribute("disabled")));
            Assert.Null(session.Draft);
            Directory.Delete(path);
            return;
        }

        Directory.Delete(path);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.NotCreated, null, AgentWorkbenchOutcome.Rejected,
            "Try again.", context.OperationId, false));
        ClickAndWait(FindButton(page, "Initialize run"));
        page.WaitForAssertion(() => Assert.Equal(2, agent.InitializeRequests));
        Assert.True(File.Exists(path));
        Assert.DoesNotContain("This draft was removed in another window.", page.Markup);
    }

    [Fact]
    public async Task Library_PendingUnknownDraft_ResumeHandlerRefusesDifferentDraft()
    {
        var agent = Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        ClickAndWait(FindButton(page, "Initialize run"));
        ClickAndWait(FindButton(page, "Open run library"));
        page.WaitForAssertion(() => Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled")));

        await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));

        Assert.Same(original, session.Draft!.Value.Fields);
        Assert.False(session.SetupVisible);
    }

    /// <summary>Checks that the library prioritizes an unknown initialization result over an earlier save failure.</summary>
    [Fact]
    public async Task Library_UnknownInitializeResult_TakesPrecedenceOverSaveFailure()
    {
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var other = await SeedDraftAsync("another deck");
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        session.DraftSaveFailed = true;

        ClickAndWait(FindButton(page, "Initialize run"));
        Assert.True(session.DraftSaveFailed);
        ClickAndWait(FindButton(page, "Open run library"));

        Assert.Contains("Finish or cancel the draft whose run could not be confirmed before opening another.", page.Markup);
        Assert.DoesNotContain("Your current draft is not saved yet.", page.Markup);
        Assert.DoesNotContain("Reopen draft", page.Markup);
        page.WaitForAssertion(() => Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled")));
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));
        Assert.False(FindButton(page, "New run").HasAttribute("disabled"));

        ClickAndWait(FindButton(page, "New run"));
        Assert.Contains("Step 4 of 4", page.Markup);
        Assert.Same(original, session.Draft!.Value.Fields);
    }

    /// <summary>Checks that an unsaved new draft cannot be replaced and can be reopened from the library.</summary>
    [Fact]
    public async Task Library_FirstDraftSaveFailure_BlocksReplacementAndReopensWizard()
    {
        var other = await SeedDraftAsync("another deck");
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        var path = DraftPath;
        Directory.CreateDirectory(path);
        await EditWizardSourceAsync(page);
        Assert.True(session.DraftSaveFailed);
        Assert.False(File.Exists(path));
        Assert.NotEqual(other, session.DraftId);

        await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
        page.Render();
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "LoadSavedDraftAsync"));
        page.Render();
        Assert.True(FindButton(page, "New run").HasAttribute("disabled"));
        Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled"));
        await page.InvokeAsync(() =>
        {
            typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
        });
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));
        Assert.Same(original, session.Draft!.Value.Fields);
        Assert.False(session.SetupVisible);

        ClickAndWait(FindButton(page, "Reopen draft"));
        Assert.Contains("Step 1 of 4", page.Markup);
        Assert.Same(original, session.Draft!.Value.Fields);
        Directory.Delete(path);
    }

    /// <summary>Checks that keeping a removed draft saves immediately and protects the draft if saving fails.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wizard_KeepWorking_RecreatesRemovedDraftOrBlocksReplacement(bool failSave)
    {
        var agent = Connect(AgentMode.Tune);
        var other = await SeedDraftAsync("another deck");
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value;
        var path = DraftPath;
        File.Delete(path);
        ClickAndWait(FindButton(page, "Initialize run"));
        Assert.Contains("This draft was removed in another window.", page.Markup);
        Assert.Equal(0, agent.InitializeRequests);

        if (failSave)
        {
            Directory.CreateDirectory(path);
        }

        ClickAndWait(FindButton(page, "Keep working"));
        if (failSave)
        {
            Assert.True(session.DraftSaveFailed);
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
            page.Render();
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "LoadSavedDraftAsync"));
            page.Render();
            Assert.True(FindButton(page, "New run").HasAttribute("disabled"));
            Assert.True(FindButton(page, "Resume draft").HasAttribute("disabled"));
            await page.InvokeAsync(() =>
            {
                typeof(AgentWorkbench).GetMethod("ShowSetup", PageMembers)!.Invoke(page.Instance, null);
            });
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "ResumeDraft", other));
            Assert.Same(original.Fields, session.Draft!.Value.Fields);
            Assert.False(session.SetupVisible);
            ClickAndWait(FindButton(page, "Reopen draft"));
            Assert.Contains("Step 4 of 4", page.Markup);
            Directory.Delete(path);
        }
        else
        {
            Assert.True(File.Exists(path));
            var saved = Assert.IsType<AgentRunDraftFile>(
                await Services.GetRequiredService<AgentRunDraftStorage>().LoadAsync(session.DraftId, default));
            Assert.Equal(original.Step, saved.Step);
            Assert.Equal(original.Fields.Source, saved.Fields.Source);
            Assert.NotNull(saved.Fields.Import);
        }

        ClickAndWait(FindButton(page, "Initialize run"));
        Assert.Equal(1, agent.InitializeRequests);
        Assert.Null(session.Draft);
    }

    /// <summary>Checks that resuming the current draft reveals a newer version saved by another session.</summary>
    [Fact]
    public async Task Library_ResumingCurrentDraftWithNewerFile_ShowsConflict()
    {
        Connect(AgentMode.Tune);
        var page = OpenReviewedDraft();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value;
        var revision = session.DraftRevision;
        var storage = Services.GetRequiredService<AgentRunDraftStorage>();
        var result = await storage.SaveAsync(session.DraftId, Guid.NewGuid(), revision, false, false,
            original.Fields, original.Step, default);
        Assert.True(result.Counter > revision.Counter);

        await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
        page.Render();
        page.WaitForAssertion(() => Assert.False(FindButton(page, "Resume draft").HasAttribute("disabled")));
        ClickAndWait(FindButton(page, "Resume draft"));

        Assert.Same(original.Fields, session.Draft!.Value.Fields);
        Assert.Contains("This draft was changed in another window.", page.Markup);
        Assert.NotNull(FindButton(page, "Keep mine"));
        Assert.NotNull(FindButton(page, "Load the other version"));
    }

    [Fact]
    public async Task DraftDeck_ResumingCurrentDraftDuringImport_PreservesAndSavesResult()
    {
        var agent = Connect(AgentMode.Tune);
        var completion = new TaskCompletionSource<AgentWorkbenchResult<AgentRunSpecDraft>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.DraftOverride = _ => completion.Task;
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page);
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var original = session.Draft!.Value.Fields;
        var pending = await StartWizardActionAsync(page, "Draft deck");
        try
        {
            page.WaitForAssertion(() => Assert.True(original.IsDrafting));
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
            page.Render();
            page.WaitForAssertion(() => Assert.NotNull(FindButton(page, "Resume draft")));
            ClickAndWait(FindButton(page, "Resume draft"));
            Assert.Same(original, session.Draft!.Value.Fields);
            await page.InvokeAsync(() => InvokePageTask(page.Instance, "OpenLibrary"));
        }
        finally
        {
            completion.TrySetResult(AgentRunSetupWizardTests.SuccessfulDraft());
            await pending;
        }

        var saved = await Services.GetRequiredService<AgentRunDraftStorage>().LoadAsync(DraftId, default);
        Assert.NotNull(saved?.Fields.Import);
        Assert.NotNull(original.Import);
    }

    [Fact]
    public async Task Library_UnreadableResumeAndFailedDiscard_KeepRowAndSuccessfulRetryClearsError()
    {
        var id = await SeedDraftAsync("another deck");
        var path = PathForDraft(id);
        var page = Render<AgentWorkbench>();
        page.WaitForAssertion(() => Assert.NotNull(FindButton(page, "Resume draft")));

        File.Delete(path);
        Directory.CreateDirectory(path);
        ClickAndWait(FindButton(page, "Resume draft"));
        Assert.Contains("The saved draft could not be opened. Try again.", page.Markup);
        Assert.NotNull(FindButton(page, "Resume draft"));
        ClickAndWait(FindButton(page, "Discard draft"));
        Assert.Contains("The saved draft could not be discarded. Try again.", page.Markup);

        Directory.Delete(path);
        ClickAndWait(FindButton(page, "Discard draft"));
        Assert.DoesNotContain("The saved draft could not be discarded. Try again.", page.Markup);
        Assert.DoesNotContain("Resume draft", page.Markup);
    }

    [Fact]
    public async Task Wizard_KeepMineUpdatesRevisionForTwoSubsequentSaves()
    {
        var first = Render<AgentWorkbench>();
        ClickAndWait(FindButton(first, "New run"));
        await EditWizardSourceAsync(first);
        var path = DraftPath;
        using var otherTab = new AgentWorkbenchPageTests(DraftDirectory);
        var second = otherTab.Render<AgentWorkbench>();
        second.WaitForAssertion(() => Assert.NotNull(FindButton(second, "Resume draft")));
        ClickAndWait(FindButton(second, "Resume draft"));
        await EditWizardSourceAsync(first, "https://archidekt.com/decks/456");
        await EditWizardSourceAsync(second, "https://archidekt.com/decks/789");
        ClickAndWait(FindButton(second, "Keep mine"));

        const string next = "https://archidekt.com/decks/112";
        await EditWizardSourceAsync(second, next);
        Assert.Contains(next, await File.ReadAllTextAsync(path));
        const string last = "https://archidekt.com/decks/113";
        await EditWizardSourceAsync(second, last);
        var latest = await File.ReadAllTextAsync(path);
        Assert.Contains(last, latest);
        await EditWizardSourceAsync(first, "https://archidekt.com/decks/114");
        Assert.Contains("This draft was changed in another window.", first.Markup);
        Assert.Equal(latest, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task InitializeWizard_AfterDisposal_DoesNotPublishPreparation()
    {
        Connect(AgentMode.Tune);
        var page = OpenReviewedDraft();
        var component = page.Instance;
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var notifications = 0;
        session.DraftPreparationChanged += () => notifications++;
        await this.DisposeComponentsOnDispatcherAsync();

        await InvokePageTask(component, "InitializeWizardAsync",
            DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests.InitializeRequest());

        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task Wizard_ResumedDraftWithDefaultRevision_SaveRefusesToRecreateRemovedFile()
    {
        Directory.CreateDirectory(DraftFolder);
        var path = PathForDraft(Guid.NewGuid());
        var snapshot = AgentRunDraftSnapshot.Capture(new AgentRunDraftState(), 1) with
        {
            Version = 1,
            SavedAtUtc = DateTimeOffset.UnixEpoch
        };
        await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(snapshot));
        var page = Render<AgentWorkbench>();
        page.WaitForAssertion(() => Assert.NotNull(FindButton(page, "Resume draft")));
        ClickAndWait(FindButton(page, "Resume draft"));
        File.Delete(path);

        await EditWizardSourceAsync(page);

        page.WaitForAssertion(() => Assert.Contains("This draft was removed in another window.", page.Markup));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task InitializeWizard_UnknownConflict_DoesNotOfferLoadOtherVersion()
    {
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var page = OpenReviewedDraft();
        ClickAndWait(FindButton(page, "Initialize run"));
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var storage = Services.GetRequiredService<AgentRunDraftStorage>();
        await storage.SaveAsync(DraftId, Guid.NewGuid(), session.DraftRevision, true, false,
            new AgentRunDraftState(), 1, default);
        await page.InvokeAsync(() => Services.GetRequiredService<AgentRunSetupCoordinator>().RecordLibraryCheck(true));

        var request = DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests.InitializeRequest();
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "InitializeWizardAsync", request));

        page.WaitForAssertion(() =>
        {
            Assert.Contains("This draft was changed in another window.", page.Markup);
            Assert.DoesNotContain("Load the other version", page.Markup);
        });
        Assert.Equal(1, agent.InitializeRequests);
    }

    [Fact]
    public async Task KeepMine_UnknownDraftChangedElsewhere_OverwritesOnlyAfterLibraryConfirmation()
    {
        const string hint = "To keep your version, first tick \"I checked the run library and the run is not there\".";
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.TimedOut,
            "Timed out.", context.OperationId, false));
        var page = OpenReviewedDraft();
        ClickAndWait(FindButton(page, "Initialize run"));
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var storage = Services.GetRequiredService<AgentRunDraftStorage>();
        var id = DraftId;
        var originalSource = session.Draft!.Value.Fields.Source;
        await storage.SaveAsync(id, Guid.NewGuid(), session.DraftRevision, true, false,
            new AgentRunDraftState { Source = "https://archidekt.com/decks/456" }, 1, default);

        const string libraryCheck = "I checked the run library and the run is not there";
        await LibraryCheckAsync(true);
        var request = DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests.InitializeRequest();
        await page.InvokeAsync(() => InvokePageTask(page.Instance, "InitializeWizardAsync", request));
        page.WaitForAssertion(() => Assert.Contains("This draft was changed in another window.", page.Markup));

        await LibraryCheckAsync(false);
        Assert.True(FindButton(page, "Keep mine").HasAttribute("disabled"));
        Assert.Contains(hint, page.Find("section[aria-labelledby=run-setup-heading]").TextContent);

        await LibraryCheckAsync(true);
        Assert.DoesNotContain(hint, page.Find("section[aria-labelledby=run-setup-heading]").TextContent);
        Assert.False(FindButton(page, "Keep mine").HasAttribute("disabled"));
        ClickAndWait(FindButton(page, "Keep mine"));

        var saved = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(id, default));
        Assert.Equal(originalSource, saved.Fields.Source);
        Assert.DoesNotContain("This draft was changed in another window.", page.Markup);

        Task LibraryCheckAsync(bool isChecked) => page.FindAll("label")
            .Single(label => label.TextContent.Contains(libraryCheck, StringComparison.Ordinal))
            .QuerySelector("input[type=checkbox]")!.ChangeAsync(new ChangeEventArgs { Value = isChecked })
            .WaitAsync(WorkbenchLoadTimeout);
    }

    [Fact]
    public async Task InitializeWizard_DisposedBetweenFileDeletionAndDispatch_StillRecoversFailedDraft()
    {
        var agent = Connect(AgentMode.Tune);
        agent.InitializeOverride = (context, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.NotCreated, null, AgentWorkbenchOutcome.Rejected,
            "Try again.", context.OperationId, false));
        var page = OpenReviewedDraft();
        var path = DraftPath;
        var request = DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests.InitializeRequest();
        var gate = Assert.IsType<SemaphoreSlim>(typeof(AgentRunDraftStorage).GetField("FileOperations",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null));
        var continuation = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pending = Task.CompletedTask;
        await gate.WaitAsync();
        try
        {
            await page.InvokeAsync(() =>
            {
                var rendererContext = SynchronizationContext.Current!;
                SynchronizationContext.SetSynchronizationContext(new PauseFirstPostContext(rendererContext, continuation));
                try
                {
                    pending = InvokePageTask(page.Instance, "InitializeWizardAsync", request);
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(rendererContext);
                }
            });
        }
        finally
        {
            gate.Release();
        }

        // The file operation finishes before its continuation can dispatch Initialize.
        var resume = await continuation.Task.WaitAsync(WorkbenchLoadTimeout);
        try
        {
            Assert.False(File.Exists(path));
            Assert.Equal(0, agent.InitializeRequests);
            await this.DisposeComponentsOnDispatcherAsync();
        }
        finally
        {
            resume();
            await pending.WaitAsync(WorkbenchLoadTimeout);
        }

        Assert.Equal(1, agent.InitializeRequests);
        Assert.True(File.Exists(path));
    }

    private sealed class PauseFirstPostContext(SynchronizationContext rendererContext, TaskCompletionSource<Action> first)
        : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (!first.TrySetResult(() => rendererContext.Post(callback, state)))
            {
                rendererContext.Post(callback, state);
            }
        }
    }

    private IRenderedComponent<AgentWorkbench> OpenReviewedDraft()
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        EditWizardSourceAsync(page).WaitAsync(WorkbenchLoadTimeout).GetAwaiter().GetResult();
        ClickAndWait(FindButton(page, "Draft deck"));
        ClickAndWait(FindButton(page, "Continue"));
        page.Find("select").Change("Trim");
        ClickAndWait(FindButton(page, "Continue"));
        ClickAndWait(FindButton(page, "Continue"));
        return page;
    }

    private static async Task<Task> StartWizardActionAsync(IRenderedComponent<AgentWorkbench> page, string button)
    {
        Task pending = Task.CompletedTask;
        await page.InvokeAsync(() =>
        {
            pending = FindButton(page, button).ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        });
        return pending;
    }

    [Fact]
    public async Task InitializeRun_NotConnected_KeepsReviewedDraft()
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var agent = Connect(AgentMode.Tune);
        agent.DisconnectInitialize = true;
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        const string url = "https://archidekt.com/decks/123";
        await page.Find("input[type=url]").TriggerEventAsync("oninput", new ChangeEventArgs { Value = url })
            .WaitAsync(WorkbenchLoadTimeout);
        ClickAndWait(FindButton(page, "Draft deck"));
        ClickAndWait(FindButton(page, "Continue"));
        page.Find("select").Change("Trim");
        ClickAndWait(FindButton(page, "Continue"));
        ClickAndWait(FindButton(page, "Continue"));
        ClickAndWait(FindButton(page, "Initialize run"));

        Assert.Contains("not connected", page.Find("[role='alert']").TextContent);
        Assert.DoesNotContain("not connected", page.Find("[role='status'][aria-live='polite']").TextContent);
        Assert.Contains("Review run policy", page.Markup);
        Assert.Contains("No run was created. Fix the problem shown above, then select Initialize run again.", page.Markup);
        Assert.False(FindButton(page, "Initialize run").HasAttribute("disabled"));
        ClickAndWait(FindButton(page, "Initialize run"));
        Assert.Equal(2, agent.InitializeRequests);
        ClickAndWait(FindButton(page, "Back"));
        ClickAndWait(FindButton(page, "Back"));
        ClickAndWait(FindButton(page, "Back"));
        Assert.Equal(url, page.Find("input[type=url]").GetAttribute("value"));
        ClickAndWait(FindButton(page, "Draft deck"));
        Assert.DoesNotContain("not connected", page.Find("[role='status'][aria-live='polite']").TextContent);
        Assert.Contains("not connected", page.Find("[role='alert']").TextContent);
    }

    /// <summary>Checks that the review reports API use without rendering the configured path.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("made-up-private/deckflow-key.txt", true)]
    public async Task Review_KeyFileSetting_ShowsNoticeWithoutPath(string? keyFile, bool showsNotice)
    {
        if (keyFile is not null)
        {
            Services.Configure<AgentWorkbenchOptions>(options => options.ApiKeyFile = keyFile);
        }

        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        Connect(AgentMode.Tune);
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page).WaitAsync(WorkbenchLoadTimeout);
        ClickAndWait(FindButton(page, "Draft deck"));
        ClickAndWait(FindButton(page, "Continue"));
        page.Find("select").Change("Trim");
        ClickAndWait(FindButton(page, "Continue"));
        ClickAndWait(FindButton(page, "Continue"));

        Assert.Contains("Before you initialize", page.Markup);
        const string notice = "Initialize may send this deck's card names to the DeckFlow API to find card categories.";
        Assert.Equal(showsNotice, page.FindAll("h3 + ul > li").Any(item => item.TextContent == notice));
        if (keyFile is not null && showsNotice)
        {
            Assert.DoesNotContain(keyFile, page.Markup);
        }
    }

    [Fact]
    public async Task DraftDeck_JournalFailure_RendersOnceAndClearsOnSourceEdit()
    {
        const string sentence = "The deck could not be imported.";
        var operationId = Guid.NewGuid();
        var agent = Connect(AgentMode.Tune);
        agent.DraftOverride = _ => Task.FromResult(
            AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(operationId, sentence));
        var journal = Services.GetRequiredService<AgentCliFailureJournal>();
        journal.Record(new AgentCliFailure(sentence, "draft_failed", operationId, []));
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        const string url = "https://archidekt.com/decks/123";
        await page.Find("input[type=url]").TriggerEventAsync("oninput", new ChangeEventArgs { Value = url })
            .WaitAsync(WorkbenchLoadTimeout);
        ClickAndWait(FindButton(page, "Draft deck"));

        Assert.Equal(2, page.Markup.Split(sentence, StringSplitOptions.None).Length);
        Assert.Contains("draft_failed", page.Find("[role='alert']").TextContent);
        Assert.Contains(operationId.ToString(), page.Find("[role='alert']").TextContent);
        Assert.Contains("Check the deck source and select Draft deck again.", page.Markup);
        Assert.Equal(url, page.Find("input[type=url]").GetAttribute("value"));
        AssertHint(page, "Continue");

        await page.Find("input[type=url]").TriggerEventAsync("oninput", new ChangeEventArgs { Value = url + "4" })
            .WaitAsync(WorkbenchLoadTimeout);
        var saved = Assert.IsType<AgentRunDraftFile>(
            await Services.GetRequiredService<AgentRunDraftStorage>().LoadAsync(DraftId, default));
        Assert.Equal(url + "4", saved.Fields.Source);

        Assert.DoesNotContain(sentence, page.Markup);
        Assert.DoesNotContain("draft_failed", page.Markup);
        Assert.DoesNotContain("Check the deck source and select Draft deck again.", page.Markup);
        AssertHint(page, "Continue");
    }

    [Fact]
    public void DraftDeck_MalformedUrl_StopsBeforeRunServiceAndShowsValidationMessage()
    {
        var agent = Connect(AgentMode.Tune);
        agent.DraftOverride = _ => throw new InvalidOperationException("The refused URL reached the run service.");
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        var field = page.Find("input[type=url]");
        field.Input("not-a-url");
        ClickAndWait(FindButton(page, "Draft deck"));

        Assert.Equal("Deck source must be an HTTP or HTTPS URL.", page.Find("[role='alert']").TextContent);
        Assert.Contains("Check the deck source and select Draft deck again.", page.Markup);
        AssertHint(page, "Continue");
        var draft = Services.GetRequiredService<AgentWorkbenchSessionState>().Draft!.Value.Fields;
        var result = Assert.IsType<AgentWorkbenchResult<AgentRunSpecDraft>>(draft.Import);
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Null(Services.GetRequiredService<AgentCliFailureJournal>().Find(result.OperationId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DraftDeck_LeavesDuringImport_PreservesPendingStateAndResult(bool succeeds)
    {
        var agent = Connect(AgentMode.Tune);
        var completion = new TaskCompletionSource<AgentWorkbenchResult<AgentRunSpecDraft>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        agent.DraftOverride = _ =>
        {
            requests++;
            return completion.Task;
        };
        var operationId = Guid.NewGuid();
        var failure = new AgentCliFailure("Draft failed.", "draft_failed", operationId, []);
        Services.GetRequiredService<AgentCliFailureJournal>().Record(failure);
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        const string url = "https://archidekt.com/decks/123";
        await page.Find("input[type=url]").TriggerEventAsync("oninput", new ChangeEventArgs { Value = url })
            .WaitAsync(WorkbenchLoadTimeout);

        var pending = await StartWizardActionAsync(page, "Draft deck");
        await this.DisposeComponentsOnDispatcherAsync();
        if (!succeeds)
        {
            completion.SetResult(AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(operationId, failure.Sentence));
            await pending;
        }

        var reopened = Render<AgentWorkbench>();
        Assert.Equal(url, reopened.Find("input[type=url]").GetAttribute("value"));
        if (succeeds)
        {
            Assert.Contains("Drafting the run from the deck...", reopened.Markup);
            Assert.True(FindButton(reopened, "Draft deck").HasAttribute("disabled"));
            completion.SetResult(AgentRunSetupWizardTests.SuccessfulDraft());
            await pending;

            Assert.Contains("Imported cards:", reopened.Markup);
            Assert.False(FindButton(reopened, "Continue").HasAttribute("disabled"));
        }
        else
        {
            Assert.Contains("draft_failed", reopened.Find("[role='alert']").TextContent);
            Assert.Contains("Check the deck source and select Draft deck again.", reopened.Markup);
            AssertHint(reopened, "Continue");
        }

        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task DraftDeck_RefusalBeforeLeaving_PreservesSourceAndValidation()
    {
        var agent = Connect(AgentMode.Tune);
        agent.DraftOverride = _ => throw new InvalidOperationException("The refused source reached the run service.");
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        page.Find("input[type=url]").Input("not-a-url");
        ClickAndWait(FindButton(page, "Draft deck"));
        var draft = Services.GetRequiredService<AgentWorkbenchSessionState>().Draft!.Value.Fields;
        Assert.False(draft.IsDrafting);
        await this.DisposeComponentsOnDispatcherAsync();

        var reopened = Render<AgentWorkbench>();

        Assert.Equal("not-a-url", reopened.Find("input[type=url]").GetAttribute("value"));
        Assert.Equal("Deck source must be an HTTP or HTTPS URL.", reopened.Find("[role='alert']").TextContent);
        Assert.Null(draft.ImportFailure);
        AssertHint(reopened, "Continue");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DraftDeck_SourceChangesDuringImport_DropsResult(bool succeed, bool returnToOriginal)
    {
        var completion = new TaskCompletionSource<AgentWorkbenchResult<AgentRunSpecDraft>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = Connect(AgentMode.Tune);
        agent.DraftOverride = _ => completion.Task;
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        var wizard = page.Find("section[aria-labelledby='run-setup-heading']");
        Assert.Equal(@"Run root in use: C:\fake-runs", wizard.PreviousElementSibling!.TextContent.Trim());
        const string url = "https://archidekt.com/decks/123";
        await page.Find("input[type=url]").TriggerEventAsync("oninput", new ChangeEventArgs { Value = url })
            .WaitAsync(WorkbenchLoadTimeout);
        Task pending = Task.CompletedTask;
        await page.InvokeAsync(() =>
        {
            pending = FindButton(page, "Draft deck").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        });

        Assert.True(page.Find("fieldset").HasAttribute("disabled"));
        AssertHint(page, "Draft deck");
        AssertHint(page, "Continue");
        var cancelHint = FindButton(page, "Cancel").GetAttribute("aria-describedby");
        Assert.Equal("Wait for the current request to finish.", page.Find($"#{cancelHint}").TextContent.Trim());
        Assert.Contains("Drafting the run from the deck...", page.FindAll("[role='status']").Select(status => status.TextContent));
        var draft = Services.GetRequiredService<AgentWorkbenchSessionState>().Draft!.Value.Fields;
        if (returnToOriginal)
        {
            // Dispatch input updates already queued when the disabled fieldset renders.
            await page.Find("input[type=url]").InputAsync(new ChangeEventArgs { Value = url + "4" });
            Assert.Equal(url + "4", draft.Source);
            await page.Find("input[type=url]").InputAsync(new ChangeEventArgs { Value = url });
            Assert.Equal(url, draft.Source);
        }
        else
        {
            // Exercise the source comparison without changing the source version.
            await page.InvokeAsync(() => { draft.Source = url + "4"; });
        }
        completion.SetResult(succeed
            ? AgentRunSetupWizardTests.SuccessfulDraft()
            : AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(Guid.NewGuid(), "Late draft failure."));
        await pending;

        Assert.False(page.Find("fieldset").HasAttribute("disabled"));
        Assert.DoesNotContain("Drafting the run from the deck...", page.Markup);
        Assert.DoesNotContain("Late draft failure.", page.Markup);
        Assert.DoesNotContain("Imported cards:", page.Markup);
        AssertHint(page, "Continue");
    }

    [Fact]
    public void SelectedRunShowsPreviewBannerAndWorkspaceHeadings()
    {
        var page = OpenRun("sample-tune");

        Assert.Equal("Preview data — not connected to the agent", page.Find(".preview-banner").TextContent);
        Assert.Equal(new[] { "Proposal review", "Deck" },
            page.FindAll(".workspace-panel h2").Select(heading => heading.TextContent));
    }

    [Fact]
    public void PreviewRunDisablesChatComposer()
    {
        var page = OpenRun("sample-tune");
        ClickAndWait(FindButton(page, "Chat"));

        Assert.True(page.Find("#workbench-message").HasAttribute("disabled"));
    }

    [Fact]
    public void AnalyzeRun_OpenProposal_HasNoDecisionControls()
    {
        using var page = OpenRun("sample-analyze");

        Assert.Equal("Sample Analyze run", page.Find("header h1").TextContent);
        ClickAndWait(FindProposalsButton(page));
        Assert.DoesNotContain(page.FindAll("button"), button =>
            button.TextContent.Trim() is "Finish run" or "Rollback" or "Accept" or "Reject…" or "Reject");
    }

    [Fact]
    public async Task DisconnectedCoordinatorLoadsPreviewAndDisablesStaleAcceptance()
    {
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = Assert.IsType<DeckFlow.Studio.Models.Agent.AgentWorkbenchSnapshot>(
            await coordinator.LoadAsync("sample-tune"));
        Assert.True(snapshot.IsPreview);
        Assert.True(Assert.Single(snapshot.Proposals).IsStale);

        var page = OpenRun("sample-tune");
        ClickAndWait(FindProposalsButton(page));
        AssertLimitHint(page, "Accept", "Not connected to the agent");
        Assert.True(FindButton(page, "Finish run").HasAttribute("disabled"));
    }

    [Fact]
    public void PreviewHeaderShowsUnenforcedAutonomy()
    {
        var header = OpenRun("sample-tune").Find("header").TextContent;
        Assert.Contains("Supervised optimization", header);
        Assert.Contains("(not enforced)", header);
        Assert.DoesNotContain("Approval required", header);
    }

    /// <summary>Checks connected revision labels throughout the workbench.</summary>
    [Fact]
    public async Task ConnectedWorkbenchDisplaysRevisionLabels()
    {
        var agent = Connect(AgentMode.Tune);
        agent.HistoricalLabel = null;
        agent.PreviewCandidateId = agent.HistoricalRevisionId;
        agent.RevisionValidationReason = AgentDeckValidationReason.LegalityUnknown;
        var current = "Current";
        var historical = $"Revision {agent.HistoricalRevisionId.ToString("N")[..8]}";
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.ListRunsAsync();
        await coordinator.LoadAsync(agent.RunId.ToString());
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });

        var page = OpenRun(agent.RunId.ToString());
        Assert.Equal(current, page.FindAll("header dt").Single(term => term.TextContent == "Revision").NextElementSibling!.TextContent);
        ClickAndWait(FindProposalsButton(page));
        Assert.Equal(new[] { current, historical }, page.FindAll(".proposal-id").Skip(1).Select(item => item.TextContent.Trim()));
        ClickAndWait(FindButton(page, "History"));
        Assert.Contains(page.FindAll(".revision-history-list button"), button => button.TextContent.Trim().StartsWith(current, StringComparison.Ordinal));
        ClickAndWait(FindButton(page, historical));
        Assert.Contains($"Selected revision {historical}.", page.Markup);
        ClickAndWait(FindButton(page, "Compare versions"));
        Assert.Equal($"{current} → {historical}", page.Find("#workbench-stage article h3").TextContent.Trim());
        Assert.Contains($"{current}: Inherited", page.Find("#workbench-stage article").TextContent);
        Assert.Contains($"{historical}: Inherited", page.Find("#workbench-stage article").TextContent);
        AssertNoRenderedGuid(page);
    }

    /// <summary>Checks the library revision label for a connected run.</summary>
    [Fact]
    public void ConnectedLibraryDisplaysShortRevisionLabel()
    {
        var agent = Connect(AgentMode.Tune);
        var page = Render<AgentWorkbench>();
        Assert.Contains($"Revision {agent.CurrentRevisionId.ToString("N")[..8]}", page.Find(".run-library li span").TextContent);
        AssertNoRenderedGuid(page);
    }

    private static void AssertNoRenderedGuid(IRenderedComponent<AgentWorkbench> page)
    {
        foreach (var root in page.Nodes.OfType<AngleSharp.Dom.IElement>())
        {
            var display = (AngleSharp.Dom.IElement)root.Clone(true);
            foreach (var payload in display.QuerySelectorAll(".workbench-export textarea, .run-launch-block pre[aria-label='Launch command']"))
            {
                payload.Remove();
            }

            Assert.DoesNotMatch(@"(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b", display.TextContent);
        }
    }

    [Fact]
    public async Task TuneCompareUsesCurrentThenSelectedHistoricalRevisionAndShowsEvidence()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenRun(agent.RunId.ToString());

        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Older"));
        ClickAndWait(FindButton(page, "Compare versions"));

        Assert.Equal((agent.RunId, agent.CurrentRevisionId, agent.OlderRevisionId),
            Assert.Single(agent.RevisionComparisons));
        Assert.Empty(agent.AnalyzeComparisons);
        var evidence = page.Find(".evidence-list li").TextContent;
        Assert.Contains("Scryfall", evidence);
        Assert.Contains("Current", evidence);
        Assert.DoesNotContain(agent.CurrentRevisionId.ToString(), evidence);
        Assert.Contains("Provisional", evidence);
        Assert.Contains("Compared revisions", page.Find("[role='status'][aria-live='polite']").TextContent);

        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.ObserveAsync(new()
        {
            RunId = agent.RunId,
            RevisionId = agent.CurrentRevisionId,
            Tool = AgentObservationTool.Bracket
        });

        var snapshot = coordinator.GetSnapshot(agent.RunId.ToString())!;
        var bracket = Assert.Single(snapshot.Evidence, item => item.ObservationTool == AgentObservationTool.Bracket);
        // Vary display text independently of tool identity so this catches filters that use the display label.
        await coordinator.CompareAsync(snapshot with { Evidence = [bracket with { Tool = "Bracket rating" }] },
            agent.OlderRevisionId.ToString());
        var comparison = Assert.Single(coordinator.GetSnapshot(agent.RunId.ToString())!.Comparisons);
        Assert.Contains("Current:", Assert.Single(comparison.BracketEvidence));
    }

    [Fact]
    public void AnalyzeCompareUsesRunComparison()
    {
        var agent = Connect(AgentMode.Analyze);
        var page = OpenRun(agent.RunId.ToString());

        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Compare versions"));

        Assert.Equal(agent.RunId, Assert.Single(agent.AnalyzeComparisons));
        Assert.Empty(agent.RevisionComparisons);
    }

    [Fact]
    public void ConnectedRunRendersInheritedGateAndSealedKnowledgeSource()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenRun(agent.RunId.ToString());

        Assert.Contains("Inherited", page.Find(".gate-status").TextContent);
        Assert.Contains("Production categories", page.Find("header").TextContent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownGoalOrStalePreviewDisablesAcceptanceOnConnectedRun(bool stale)
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.LoadAsync(agent.RunId.ToString());
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = stale ? agent.HistoricalRevisionId : agent.CurrentRevisionId }
        });

        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindProposalsButton(page));

        Assert.Contains(stale ? "Stale preview" : "Unknown goal preview", page.Find("#workbench-stage").TextContent);
        var snapshot = coordinator.GetSnapshot(agent.RunId.ToString())!;
        Assert.Equal(stale, Assert.Single(snapshot.Proposals).IsStale);
        AssertLimitHint(page, "Accept", stale ? StaleProposalReason(page, snapshot) : "Accept is off: 1 unknown goal.");
        Assert.False(FindButton(page, "Reject…").HasAttribute("disabled"));
    }

    /// <summary>Checks acceptance against the authoritative candidate decision and required gates.</summary>
    /// <param name="decision">The candidate decision.</param>
    /// <param name="gate">The required gate status.</param>
    [Theory]
    [InlineData(AgentEvaluationDecision.Accepted, AgentEvaluationGateStatus.Failed)]
    [InlineData(AgentEvaluationDecision.Rejected, AgentEvaluationGateStatus.Passed)]
    [InlineData(AgentEvaluationDecision.Accepted, AgentEvaluationGateStatus.Unknown)]
    public async Task FailedBlockedOrUnknownRequiredGateDisablesAcceptance(
        AgentEvaluationDecision decision, AgentEvaluationGateStatus gate)
    {
        var agent = Connect(AgentMode.Tune);
        agent.PreviewEvaluation = new()
        {
            Decision = decision,
            Reason = "Review required",
            Gates = [new() { Status = gate, Reason = "Required gate" }]
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.LoadAsync(agent.RunId.ToString());
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });

        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindProposalsButton(page));

        AssertLimitHint(page, "Accept", gate switch
        {
            AgentEvaluationGateStatus.Failed => "Accept is off: 1 failed gate.",
            AgentEvaluationGateStatus.Unknown => "Accept is off: 1 unknown gate.",
            _ => "Review required"
        });
        Assert.Contains("Required gate", page.Find("#workbench-stage").TextContent);
    }

    [Fact]
    public async Task Reject_ConnectedPreview_SendsReasonAsTyped()
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.LoadAsync(agent.RunId.ToString());
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });

        using var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindProposalsButton(page));
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true);
        focus.SetVoidResult();
        ClickAndWait(FindButton(page, "Reject…"));
        var reason = ".stage-actions input[required][maxlength=2048]";
        Assert.Single(focus.Invocations).Arguments[0].ShouldBeElementReferenceTo(page.Find(reason));
        page.Find(reason).Input("   ");
        Assert.True(FindButton(page, "Reject").HasAttribute("disabled"));
        ClickAndWait(FindButton(page, "Reject"));

        Assert.Empty(agent.RejectRequests);
        Assert.Equal("   ", ((AngleSharp.Html.Dom.IHtmlInputElement)page.Find(reason)).Value);
        Assert.Contains("Rejection reason (required)", page.Find(reason).ParentElement!.TextContent);

        const string rationale = "  Keep the current revision  ";
        page.Find(reason).Input(rationale);

        Assert.False(FindButton(page, "Reject").HasAttribute("disabled"));

        ClickAndWait(FindButton(page, "Reject"));

        Assert.Equal(rationale, Assert.Single(agent.RejectRequests).Rationale);
    }

    [Fact]
    public async Task DoubleClickFinishSharesInFlightCallAndDisablesButton()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenRun(agent.RunId.ToString());
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = coordinator.GetSnapshot(agent.RunId.ToString())!;

        var click = FindButton(page, "Finish run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        try
        {
            await agent.FinishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.WaitForAssertion(() => Assert.True(FindButton(page, "Finish run").HasAttribute("disabled")));
            var first = coordinator.FinishAsync(snapshot);
            var second = coordinator.FinishAsync(snapshot);
            Assert.Same(first, second);
            var context = Assert.Single(agent.FinishCalls);
            Assert.Equal(AgentWorkbenchCaller.Owner, context.Caller);
            Assert.NotEqual(Guid.Empty, context.OperationId);
        }
        finally
        {
            agent.FinishCompletion.TrySetResult(AgentWorkbenchResult<AgentRunOutcome>.Succeeded(Guid.NewGuid(),
                new()
                {
                    SelectedRevisionId = agent.OlderRevisionId,
                    IsFinalized = true,
                    Uncertainties = [$"Internal combo path for {Guid.NewGuid()}."]
                }, "Finished"));
            await click;
        }

        Assert.Equal("The finish record lists 1 open uncertainty.",
            Assert.Single(coordinator.GetSnapshot(agent.RunId.ToString())!.FinishEvidenceGaps));
        Assert.Equal("Finished", page.Find("[role='status'][aria-live='polite']").TextContent);
        Assert.Equal("Chat", page.Find("#workbench-stage h2").TextContent);
        StubFocusInterop();
        ClickAndWait(FindButton(page, "Export"));
        Assert.Contains("Selected final revision Older differs from current revision Current",
            page.Find("#workbench-stage").TextContent);
    }

    [Fact]
    public void GateBadgeShowsStatusText()
    {
        var page = OpenRun("sample-tune");

        Assert.Contains("Pass", page.Find(".gate-status").TextContent);
        Assert.Equal("true", page.Find(".gate-status span").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void TabsKeepAccessibleStateAndRunHealthReplacesEvaluationColumn()
    {
        var page = OpenRun("sample-tune");

        ClickAndWait(FindButton(page, "Activity"));
        Assert.Equal("Activity", page.Find("#workbench-stage h2").TextContent);
        Assert.Equal("true", FindButton(page, "Activity").GetAttribute("aria-pressed"));

        Assert.Equal("Deck", page.Find("#workbench-deck h2").TextContent);

        Assert.Empty(page.FindAll(".evaluation-toggle, .evaluation-panel, #workbench-evaluation"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Evaluation");
        Assert.False(page.Find("details.run-health").HasAttribute("open"));
        Assert.StartsWith("Run health:", page.Find(".run-health > summary").TextContent.Trim());
    }

    /// <summary>Checks that a GUID in the URL resolves to the same run used by observations.</summary>
    [Fact]
    public async Task UppercaseRunIdLoadsAndObserves()
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();

        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString().ToUpperInvariant());
        var message = await coordinator.ObserveAsync(new()
        {
            RunId = agent.RunId,
            RevisionId = agent.CurrentRevisionId,
            Tool = AgentObservationTool.Analysis
        });

        Assert.Equal(agent.RunId.ToString(), snapshot?.Run.RunId);
        Assert.Equal("Observation outcome", message);
        Assert.Single(coordinator.GetSnapshot(agent.RunId.ToString())!.Evidence);
    }

    /// <summary>Checks that a missing status after an observation does not hide its outcome.</summary>
    [Fact]
    public async Task ObservationReturnsOutcomeWhenRefreshFindsNoStatus()
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.LoadAsync(agent.RunId.ToString());
        agent.StatusMissing = true;

        var message = await coordinator.ObserveAsync(new()
        {
            RunId = agent.RunId,
            RevisionId = agent.CurrentRevisionId,
            Tool = AgentObservationTool.Analysis
        });

        Assert.Equal("Observation outcome", message);
        Assert.Null(coordinator.GetSnapshot(agent.RunId.ToString()));
    }

    /// <summary>Checks how the coordinator displays measured goal outcomes.</summary>
    /// <param name="status">The Core evaluation status.</param>
    /// <param name="bounds">Whether the measurement met its bounds.</param>
    /// <param name="evidence">The measurement evidence status.</param>
    /// <param name="expected">The expected display status.</param>
    [Theory]
    [InlineData(AgentGoalEvaluationStatus.Improved, false, AgentEvidenceStatus.Available, "Fail")]
    [InlineData(AgentGoalEvaluationStatus.RegressionBeyondTolerance, true, AgentEvidenceStatus.Available, "Fail")]
    [InlineData(AgentGoalEvaluationStatus.Improved, true, AgentEvidenceStatus.Available, "Pass")]
    [InlineData(AgentGoalEvaluationStatus.ToleratedRegression, true, AgentEvidenceStatus.Available, "Pass")]
    [InlineData(AgentGoalEvaluationStatus.Neutral, true, AgentEvidenceStatus.Available, "NoMeasuredImprovement")]
    [InlineData(AgentGoalEvaluationStatus.Unknown, null, AgentEvidenceStatus.Available, "Unknown")]
    [InlineData(AgentGoalEvaluationStatus.Unknown, null, AgentEvidenceStatus.Partial, "Provisional")]
    public async Task MapsMeasuredGoalStatus(AgentGoalEvaluationStatus status, bool? bounds,
        AgentEvidenceStatus evidence, string expected)
    {
        var agent = Connect(AgentMode.Tune);
        agent.RevisionGoal = new()
        {
            GoalIndex = 0,
            Goal = new(),
            Status = status,
            Reason = "Evaluation outcome",
            MeetsBounds = bounds,
            Measurement = new() { Status = evidence }
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();

        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());

        Assert.Equal(expected, Assert.Single(snapshot!.Goals).Status.ToString());
    }

    [Theory]
    [InlineData(3, null, false)]
    [InlineData(null, 5, false)]
    [InlineData(null, null, true)]
    public async Task LoadAsync_NeutralGoalWithinBounds_DisplaysPass(int? floor, int? ceiling, bool maintain)
    {
        var agent = Connect(AgentMode.Tune);
        agent.RevisionGoal = new()
        {
            GoalIndex = 0,
            Goal = new()
            {
                Kind = AgentGoalKind.Bracket,
                Floor = floor,
                Ceiling = ceiling,
                Direction = maintain ? AgentGoalDirection.Maintain : default
            },
            Status = AgentGoalEvaluationStatus.Neutral,
            Reason = "Bracket meets the goal",
            MeetsBounds = true,
            Delta = 0,
            Measurement = new() { Status = AgentEvidenceStatus.Available, Before = 4, After = 4 }
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();

        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());

        Assert.Equal(DeckFlow.Studio.Models.Agent.AgentDisplayStatus.Pass, Assert.Single(snapshot!.Goals).Status);
    }

    [Theory]
    [InlineData("90.73770491803278688524590164", "91.98333333333333333333333333", "90.74", "91.98")]
    [InlineData("4.000", "1.500", "4", "1.5")]
    public async Task LoadAsync_MeasuredGoal_FormatsAtMostTwoDecimalPlaces(
        string before, string after, string expectedBefore, string expectedAfter)
    {
        var agent = Connect(AgentMode.Tune);
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        agent.RevisionGoal = new()
        {
            GoalIndex = 0,
            Goal = new(),
            Status = AgentGoalEvaluationStatus.Improved,
            Reason = "Measured improvement",
            Measurement = new()
            {
                Status = AgentEvidenceStatus.Available,
                Before = decimal.Parse(before, invariant),
                After = decimal.Parse(after, invariant)
            }
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();

        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());

        var goal = Assert.Single(snapshot!.Goals);
        Assert.Equal(decimal.Parse(expectedBefore, invariant).ToString(), goal.Before);
        Assert.Equal(decimal.Parse(expectedAfter, invariant).ToString(), goal.After);
    }

    [Fact]
    public async Task PreviewAsync_MeasuredGoal_FormatsAtMostTwoDecimalPlaces()
    {
        var agent = Connect(AgentMode.Tune);
        agent.PreviewEvaluation = new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Evaluation accepted",
            Goals = [new()
            {
                GoalIndex = 0,
                Goal = new(),
                Status = AgentGoalEvaluationStatus.Improved,
                Reason = "Measured improvement",
                Measurement = new()
                {
                    Status = AgentEvidenceStatus.Available,
                    Before = 90.73770491803278688524590164m,
                    After = 91.98333333333333333333333333m
                }
            }]
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.LoadAsync(agent.RunId.ToString());

        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });

        var proposal = Assert.Single(coordinator.GetSnapshot(agent.RunId.ToString())!.Proposals);
        var goal = Assert.Single(proposal.Goals);
        Assert.Equal(90.74m.ToString(), goal.Before);
        Assert.Equal(91.98m.ToString(), goal.After);
    }

    [Fact]
    public async Task CompareAsync_MeasuredRevisionGoal_FormatsAtMostTwoDecimalPlaces()
    {
        var agent = Connect(AgentMode.Tune);
        agent.RevisionGoal = new()
        {
            GoalIndex = 0,
            Goal = new(),
            Status = AgentGoalEvaluationStatus.Improved,
            Reason = "Measured improvement",
            Measurement = new()
            {
                Status = AgentEvidenceStatus.Available,
                Before = 90.73770491803278688524590164m,
                After = 91.98333333333333333333333333m
            }
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());

        await coordinator.CompareAsync(snapshot!, agent.OlderRevisionId.ToString());

        var comparison = Assert.Single(coordinator.GetSnapshot(agent.RunId.ToString())!.Comparisons);
        var goal = Assert.Single(comparison.Goals);
        Assert.Equal(91.98m.ToString(), goal.Before);
        Assert.Equal(91.98m.ToString(), goal.After);
    }

    [Fact]
    public async Task LoadRevisionExportAsync_ReopenedSelectedRevisionWithUnreadableFinishEvidenceAndNoGates_ReturnsUnknown()
    {
        var agent = Connect(AgentMode.Tune);
        agent.HasFinalRevision = true;
        agent.RevisionGateStatus = null;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        var snapshot = await coordinator.LoadAsync(runId);
        for (var refresh = 0; refresh < 3; refresh++)
        {
            snapshot = await coordinator.RefreshAfterFirstActionAsync(runId, CancellationToken.None);
        }

        Assert.NotNull(snapshot);
        Assert.Equal(agent.CurrentRevisionId, snapshot.SelectedFinalRevisionId);
        Assert.Null(snapshot.StoppingReason);
        Assert.Equal(1, agent.OutcomeRequests);

        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.CurrentRevisionId.ToString(), CancellationToken.None);
        Assert.NotNull(export);
        Assert.Equal(DeckFlow.Studio.Models.Agent.AgentDisplayStatus.Unknown, export.Status);
        Assert.Contains("Finish evidence could not be read.", export.EvidenceGaps);
    }

    [Theory]
    [InlineData(0, false, AgentDisplayStatus.Pass)]
    [InlineData(1, false, AgentDisplayStatus.Provisional)]
    [InlineData(3, false, AgentDisplayStatus.Provisional)]
    [InlineData(0, true, AgentDisplayStatus.Provisional)]
    public async Task LoadRevisionExportAsync_ReopenedSelectedRevision_UsesStudioFinishEvidenceText(
        int uncertaintyCount, bool unmetGoal, AgentDisplayStatus expected)
    {
        const string unmetReason = "Deck count is below the target.";
        var rawId = Guid.NewGuid().ToString();
        var agent = Connect(AgentMode.Tune);
        agent.HasFinalRevision = true;
        agent.RevisionGateStatus = AgentEvaluationGateStatus.Passed;
        agent.UnmetRequirements = unmetGoal ? [new() { Kind = AgentGoalKind.DeckCount, Reason = unmetReason }] : [];
        agent.StoredOutcome = new()
        {
            IsFinalized = true,
            SelectedRevisionId = agent.CurrentRevisionId,
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Uncertainties = Enumerable.Repeat($"Combo paths for removal of {rawId} may be incomplete.", uncertaintyCount).ToArray()
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        var snapshot = await coordinator.LoadAsync(runId);

        for (var refresh = 0; refresh <= 3; refresh++)
        {
            if (refresh > 0)
            {
                snapshot = await coordinator.RefreshAfterFirstActionAsync(runId, CancellationToken.None);
            }

            Assert.NotNull(snapshot);
            var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.CurrentRevisionId.ToString(), CancellationToken.None);
            Assert.NotNull(export);
            Assert.Equal(expected, export.Status);
            Assert.Equal(AgentEvaluationStoppingReason.Satisfied, export.StoppingReason);
            if (uncertaintyCount > 0)
            {
                var expectedGap = uncertaintyCount == 1 ? "The finish record lists 1 open uncertainty."
                    : $"The finish record lists {uncertaintyCount} open uncertainties.";
                Assert.Equal(expectedGap, Assert.Single(export.EvidenceGaps));
                var dialog = Render<ExportDialog>(parameters => parameters.Add(component => component.Revision, export));
                Assert.Contains(expectedGap, dialog.Markup);
                Assert.DoesNotContain(rawId, dialog.Markup);
                Assert.DoesNotContain("Combo paths", dialog.Markup);
            }
            else
            {
                Assert.Empty(export.EvidenceGaps);
            }

            if (unmetGoal)
            {
                Assert.Contains(unmetReason, Assert.Single(export.UnmetGoals));
            }
        }

        Assert.Equal(1, agent.OutcomeRequests);
    }

    [Fact]
    public async Task LoadAsync_OutcomeReadThrows_OpensWithUnreadableFinishEvidence()
    {
        using var logs = new FinishEvidenceLogger();
        Services.AddLogging(builder => builder.AddProvider(logs));
        var agent = ConnectWithFinalRevision();
        agent.ThrowOnOutcomeRead = true;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();

        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());

        Assert.NotNull(snapshot);
        Assert.Null(snapshot.StoppingReason);
        Assert.Equal("Finish evidence could not be read.", Assert.Single(snapshot.FinishEvidenceGaps));
        logs.AssertWarning("Finish evidence read failed with exception type {ExceptionType}.",
            new KeyValuePair<string, object?>("ExceptionType", nameof(InvalidOperationException)));
    }

    [Fact]
    public async Task LoadAsync_OutcomeReadFails_RetriesAtNextOpenOnly()
    {
        var agent = ConnectWithFinalRevision();
        var outcome = agent.StoredOutcome;
        agent.StoredOutcome = null;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();

        var firstOpen = await coordinator.LoadAsync(runId);
        Assert.NotNull(firstOpen);
        Assert.Null(firstOpen.StoppingReason);

        agent.StoredOutcome = outcome;
        for (var poll = 0; poll < 3; poll++)
        {
            var refreshed = await coordinator.RefreshAfterFirstActionAsync(runId, CancellationToken.None);
            Assert.NotNull(refreshed);
            Assert.Null(refreshed.StoppingReason);
        }
        Assert.Equal(1, agent.OutcomeRequests);

        var reopened = await coordinator.LoadAsync(runId);
        Assert.NotNull(reopened);
        Assert.Equal(2, agent.OutcomeRequests);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, reopened.StoppingReason);
        Assert.Empty(reopened.FinishEvidenceGaps);
    }

    [Fact]
    public async Task LoadAsync_ComparisonArrivesDuringOutcomeRead_PreservesComparison()
    {
        var agent = ConnectWithFinalRevision();
        agent.HasFinalRevision = false;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        var initial = await coordinator.LoadAsync(runId);
        Assert.NotNull(initial);
        Assert.Empty(initial.Comparisons);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<AgentWorkbenchResult<AgentRunOutcome>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        agent.OutcomeReader = (_, token) =>
        {
            started.TrySetResult();
            return release.Task.WaitAsync(token);
        };
        agent.HasFinalRevision = true;
        var loading = coordinator.LoadAsync(runId);
        var outcome = Assert.IsType<AgentRunOutcome>(agent.StoredOutcome);
        Task<string> comparing;
        try
        {
            await started.Task.WaitAsync(FirstActionTestTimeout);
            comparing = coordinator.CompareAsync(initial, agent.OlderRevisionId.ToString());
            Assert.Single(coordinator.GetSnapshot(runId)!.Comparisons);
            Assert.False(loading.IsCompleted);
        }
        finally
        {
            release.TrySetResult(AgentWorkbenchResult<AgentRunOutcome>.Succeeded(Guid.NewGuid(), outcome, "Loaded finish evidence."));
        }

        var loaded = await loading.WaitAsync(FirstActionTestTimeout);
        await comparing.WaitAsync(FirstActionTestTimeout);
        Assert.NotNull(loaded);
        Assert.Single(loaded.Comparisons);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, loaded.StoppingReason);
    }

    [Theory]
    [InlineData(AgentEvaluationGateStatus.Failed, AgentDisplayStatus.Fail)]
    [InlineData(AgentEvaluationGateStatus.Unknown, AgentDisplayStatus.Provisional)]
    public async Task LoadRevisionExportAsync_OtherRevisionWithNonPassingGate_UsesGateStatus(
        AgentEvaluationGateStatus gate, AgentDisplayStatus expected)
    {
        var agent = ConnectWithFinalRevision();
        agent.RevisionGateStatus = gate;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);
        Assert.Equal(agent.OlderRevisionId, snapshot.SelectedFinalRevisionId);

        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.HistoricalRevisionId.ToString(), CancellationToken.None);

        Assert.NotNull(export);
        Assert.Equal(expected, export.Status);
    }

    [Theory]
    [InlineData(AgentEvaluationGateStatus.Passed, false, false, AgentDisplayStatus.Pass)]
    [InlineData(AgentEvaluationGateStatus.Passed, true, false, AgentDisplayStatus.Provisional)]
    [InlineData(AgentEvaluationGateStatus.Unknown, false, false, AgentDisplayStatus.Provisional)]
    [InlineData(AgentEvaluationGateStatus.Failed, false, false, AgentDisplayStatus.Fail)]
    [InlineData(AgentEvaluationGateStatus.Passed, false, true, AgentDisplayStatus.Fail)]
    [InlineData(null, false, true, AgentDisplayStatus.Fail)]
    [InlineData(null, false, false, AgentDisplayStatus.Unknown)]
    public async Task LoadRevisionExportAsync_IdenticalCurrentAndHistoricalFacts_ReturnSameStatus(
        AgentEvaluationGateStatus? gate, bool provisionalTool, bool rejected, AgentDisplayStatus expected)
    {
        var agent = ConnectWithFinalRevision();
        agent.RevisionGateStatus = gate;
        agent.RevisionDecision = rejected ? AgentEvaluationDecision.Rejected : AgentEvaluationDecision.Accepted;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);
        if (provisionalTool)
        {
            snapshot = snapshot with
            {
                Evidence = [new("Bracket", AgentProvider.Scryfall, agent.OlderRevisionId,
                    default, default, default, false, default, true)]
            };
        }

        var revisionId = agent.OlderRevisionId.ToString();
        var current = DeckFlow.Studio.Models.Agent.AgentRevisionExport.FromSnapshot(snapshot with { CurrentRevisionId = revisionId });
        var historical = await coordinator.LoadRevisionExportAsync(snapshot, revisionId, CancellationToken.None);

        Assert.NotNull(current);
        Assert.NotNull(historical);
        Assert.Equal(expected, current.Status);
        Assert.Equal(current.Status, historical.Status);
        Assert.Equal(current.EvidenceGaps.ToArray(), historical.EvidenceGaps.ToArray());
    }

    [Fact]
    public async Task LoadRevisionExportAsync_HistoricalRevisionIsNotSelectedFinal_ReturnsProvisional()
    {
        var agent = ConnectWithFinalRevision();
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);

        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.HistoricalRevisionId.ToString(), CancellationToken.None);

        Assert.NotNull(export);
        Assert.Equal(AgentDisplayStatus.Provisional, export.Status);
        Assert.Null(export.StoppingReason);
        Assert.Empty(export.EvidenceGaps);
    }

    [Fact]
    public async Task LoadRevisionExportAsync_HistoricalFinalRevisionWithFinishGap_ReturnsProvisional()
    {
        var agent = ConnectWithFinalRevision();
        agent.StoredOutcome = agent.StoredOutcome! with { Uncertainties = ["Internal diagnostic"] };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);

        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.OlderRevisionId.ToString(), CancellationToken.None);

        Assert.NotNull(export);
        Assert.Equal(AgentDisplayStatus.Provisional, export.Status);
        Assert.Equal("The finish record lists 1 open uncertainty.", Assert.Single(export.EvidenceGaps));
    }

    [Fact]
    public async Task LoadRevisionExportAsync_HistoricalFinalRevisionWithUnmetGoal_ReturnsProvisional()
    {
        var agent = ConnectWithFinalRevision();
        agent.UnmetRequirements = [new() { Kind = AgentGoalKind.DeckCount, Reason = "Deck count below target." }];
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);

        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.OlderRevisionId.ToString(), CancellationToken.None);

        Assert.NotNull(export);
        Assert.Equal(AgentDisplayStatus.Provisional, export.Status);
        Assert.Contains("Deck count below target.", Assert.Single(export.UnmetGoals));
    }

    [Fact]
    public async Task LoadRevisionExportAsync_SelectedFinalRevisionChanges_DoesNotReuseFinishFacts()
    {
        var agent = ConnectWithFinalRevision();
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        var first = await coordinator.LoadAsync(runId);
        Assert.NotNull(first);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, first.StoppingReason);

        agent.SelectedRevisionOverride = agent.HistoricalRevisionId;
        agent.StoredOutcome = null;
        var snapshot = await coordinator.RefreshAfterFirstActionAsync(runId, CancellationToken.None);
        Assert.NotNull(snapshot);
        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.HistoricalRevisionId.ToString(), CancellationToken.None);

        Assert.Equal(2, agent.OutcomeRequests);
        Assert.NotNull(export);
        Assert.Equal(AgentDisplayStatus.Provisional, export.Status);
        Assert.Null(export.StoppingReason);
    }

    [Fact]
    public async Task LoadRevisionExportAsync_AnotherRunSharesSelectedRevision_DoesNotReuseFinishFacts()
    {
        var agent = ConnectWithFinalRevision();
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var first = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(first);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, first.StoppingReason);

        var otherRunId = Guid.NewGuid();
        agent.AdditionalRunId = otherRunId;
        agent.StoredOutcome = null;
        var snapshot = await coordinator.LoadAsync(otherRunId.ToString());
        Assert.NotNull(snapshot);
        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.OlderRevisionId.ToString(), CancellationToken.None);

        Assert.Equal(2, agent.OutcomeRequests);
        Assert.NotNull(export);
        Assert.Equal(AgentDisplayStatus.Provisional, export.Status);
        Assert.Null(export.StoppingReason);
    }

    [Fact]
    public async Task LoadRevisionExportAsync_OutcomeSelectsDifferentRevision_DoesNotUseItsFinishFacts()
    {
        var agent = ConnectWithFinalRevision();
        agent.StoredOutcome = agent.StoredOutcome! with { SelectedRevisionId = agent.CurrentRevisionId };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);

        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.OlderRevisionId.ToString(), CancellationToken.None);

        Assert.NotNull(export);
        Assert.Equal(AgentDisplayStatus.Provisional, export.Status);
        Assert.Null(export.StoppingReason);
        Assert.Equal("Finish evidence could not be read.", Assert.Single(export.EvidenceGaps));
    }

    private FakeAgentServices ConnectWithFinalRevision()
    {
        var agent = Connect(AgentMode.Tune);
        agent.HasFinalRevision = true;
        agent.SelectedRevisionOverride = agent.OlderRevisionId;
        agent.RevisionGateStatus = AgentEvaluationGateStatus.Passed;
        agent.StoredOutcome = new()
        {
            IsFinalized = true,
            SelectedRevisionId = agent.OlderRevisionId,
            StoppingReason = AgentEvaluationStoppingReason.Satisfied
        };
        return agent;
    }

    [Fact]
    public async Task LoadRevisionExportAsync_UnfinishedRun_DoesNotReadFinishEvidence()
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);

        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.CurrentRevisionId.ToString(), CancellationToken.None);
        Assert.NotNull(export);
        Assert.Empty(export.EvidenceGaps);
        Assert.Equal(0, agent.OutcomeRequests);
    }

    [Fact]
    public async Task LoadRevisionExportAsync_SelectedOlderRevisionWithUnmetGoals_ExportsDistinctNamedLines()
    {
        const string reason = "No stored evaluation covers this goal.";
        var agent = Connect(AgentMode.Tune);
        agent.RevisionGoal = new()
        {
            GoalIndex = 0,
            Goal = new() { Kind = AgentGoalKind.Bracket },
            Status = AgentGoalEvaluationStatus.RegressionBeyondTolerance,
            MeetsBounds = false,
            Reason = reason
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        Assert.NotNull(snapshot);

        var export = await coordinator.LoadRevisionExportAsync(snapshot with
        {
            SelectedFinalRevisionId = agent.OlderRevisionId,
            UnmetGoals = [new() { Kind = AgentGoalKind.DeckCount, Reason = reason }]
        }, agent.OlderRevisionId.ToString(), CancellationToken.None);

        Assert.NotNull(export);
        Assert.Equal(new[] { $"Bracket · {reason}", $"Deck count · {reason}" }, export.UnmetGoals);
    }

    /// <summary>Checks that distinct evidence and qualitative outcomes have distinct labels.</summary>
    /// <param name="status">The Core evaluation status.</param>
    /// <param name="evidence">The evidence status, if Core supplied a measurement.</param>
    /// <param name="expected">The text shown for the goal outcome.</param>
    [Theory]
    [InlineData(AgentGoalEvaluationStatus.Unknown, AgentEvidenceStatus.NoData, "No data (verified)")]
    [InlineData(AgentGoalEvaluationStatus.Unknown, AgentEvidenceStatus.Unavailable, "Not available")]
    [InlineData(AgentGoalEvaluationStatus.Assessed, null, "Assessed")]
    public async Task DisplaysGoalEvidenceAndQualitativeAssessment(AgentGoalEvaluationStatus status,
        AgentEvidenceStatus? evidence, string expected)
    {
        var agent = Connect(AgentMode.Tune);
        agent.RevisionGoal = new()
        {
            GoalIndex = 0,
            Goal = new(),
            Status = status,
            Reason = "Evaluation outcome",
            Measurement = evidence is { } value ? new() { Status = value } : null
        };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());

        var panel = Render<GoalEvaluationPanel>(parameters => parameters.Add(component => component.Snapshot, snapshot!));

        var goal = Assert.Single(panel.FindAll(".evaluation-list[aria-labelledby='workbench-evaluation-goals'] .evaluation-row"));
        Assert.Equal(Assert.Single(snapshot!.Goals).Label, goal.QuerySelector(".evaluation-label")!.TextContent.Trim());
        var badge = (AngleSharp.Dom.IElement)goal.QuerySelector(".gate-status")!.Clone(true);
        badge.QuerySelector("[aria-hidden=true]")!.Remove();
        Assert.Equal(expected, badge.TextContent.Trim());
        Assert.Equal("Not available", goal.QuerySelector(".evaluation-before")!.TextContent);
        Assert.Equal("Not available", goal.QuerySelector(".evaluation-after")!.TextContent);
        Assert.Null(goal.QuerySelector(".evaluation-unit"));
        Assert.Equal("Evaluation outcome", goal.QuerySelector(".evaluation-detail")!.TextContent.Trim());
    }

    /// <summary>Checks that a failed comparison clears the previous result.</summary>
    /// <param name="mode">The run mode and corresponding comparison path.</param>
    [Theory]
    [InlineData(AgentMode.Analyze)]
    [InlineData(AgentMode.Tune)]
    [InlineData(AgentMode.Trim)]
    public async Task FailedCompareClearsPreviousComparison(AgentMode mode)
    {
        var agent = Connect(mode);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        var snapshot = (await coordinator.LoadAsync(runId))!;
        var historical = agent.HistoricalRevisionId.ToString();

        await coordinator.CompareAsync(snapshot, historical);
        snapshot = coordinator.GetSnapshot(runId)!;
        Assert.Single(snapshot.Comparisons);

        agent.CompareFails = true;
        var message = await coordinator.CompareAsync(snapshot, historical);

        Assert.Equal("Comparison failed", message);
        Assert.Empty(coordinator.GetSnapshot(runId)!.Comparisons);
    }

    /// <summary>Checks that a failed in-flight comparison preserves its outcome after eviction.</summary>
    [Fact]
    public async Task FailedCompareReturnsOutcomeAfterRunEviction()
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        var snapshot = (await coordinator.LoadAsync(runId))!;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.CompareRelease = completion.Task;
        agent.CompareFails = true;

        var pending = coordinator.CompareAsync(snapshot, agent.HistoricalRevisionId.ToString());
        Assert.False(pending.IsCompleted);
        agent.StatusMissing = true;
        Assert.Null(await coordinator.LoadAsync(runId));
        agent.StatusMissing = false;
        completion.SetResult();

        Assert.Equal("Comparison failed", await pending);
        Assert.Null(coordinator.GetSnapshot(runId));
    }

    /// <summary>Checks that an in-flight preview preserves its outcome after eviction.</summary>
    [Fact]
    public async Task PreviewReturnsOutcomeAfterRunEviction()
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        await coordinator.LoadAsync(runId);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.PreviewRelease = completion.Task;

        var pending = coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });
        Assert.False(pending.IsCompleted);
        agent.StatusMissing = true;
        Assert.Null(await coordinator.LoadAsync(runId));
        agent.StatusMissing = false;
        completion.SetResult();

        var message = await pending;
        Assert.Equal("Success", message);
        Assert.Null(coordinator.GetSnapshot(runId));
    }

    /// <summary>Checks that a successful compare clears stale results when a deck cannot be loaded.</summary>
    /// <param name="missingCurrent">Whether to omit the current deck instead of the historical deck.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuccessfulCompareClearsPreviousComparisonWhenDeckMissing(bool missingCurrent)
    {
        var agent = Connect(AgentMode.Tune);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        var snapshot = (await coordinator.LoadAsync(runId))!;
        var historical = agent.HistoricalRevisionId.ToString();

        await coordinator.CompareAsync(snapshot, historical);
        snapshot = coordinator.GetSnapshot(runId)!;
        Assert.Single(snapshot.Comparisons);

        agent.MissingRevisionId = missingCurrent ? agent.CurrentRevisionId : agent.HistoricalRevisionId;
        var message = await coordinator.CompareAsync(snapshot, historical);

        Assert.Equal("Compared revisions", message);
        Assert.Empty(coordinator.GetSnapshot(runId)!.Comparisons);
    }

    private FakeAgentServices Connect(AgentMode mode)
    {
        var agent = new FakeAgentServices(mode);
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService>(agent);
        Services.AddSingleton<IAgentObservationService>(agent);
        return agent;
    }

    private const string UnavailableInStudio = "not available in Studio yet";

    /// <summary>Checks that the disconnected composer and suggestions share a visible reason.</summary>
    [Theory]
    [InlineData(AgentMode.Tune)]
    [InlineData(AgentMode.Trim)]
    public void DisconnectedChatDisablesComposerAndSuggestionsWithSharedHint(AgentMode mode)
    {
        var agent = Connect(mode);
        agent.RevisionDeck =
        [
            new() { CardId = Guid.NewGuid(), Name = "Leader", Quantity = 1, Zone = AgentZone.CommandZone }
        ];
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindButton(page, "Chat"));

        var hintId = AssertVisibleDisabledHint(page, "Send", UnavailableInStudio);
        var composer = page.Find("#workbench-message");
        Assert.True(composer.HasAttribute("disabled"));
        Assert.Equal(hintId, composer.GetAttribute("aria-describedby"));

        var suggestions = page.FindAll("[aria-label='Suggested actions'] button");
        Assert.Equal(4, suggestions.Count);
        Assert.All(suggestions, button =>
        {
            Assert.True(button.HasAttribute("disabled"));
            Assert.Equal(hintId, button.GetAttribute("aria-describedby"));
        });
        Assert.Single(page.FindAll(".disabled-control-hint"), hint =>
            hint.Closest("[hidden]") is null &&
            hint.TextContent.Contains(UnavailableInStudio, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Checks that a loaded run cannot invoke disconnected proposal operations.</summary>
    [Fact]
    public async Task DisconnectedProposalServiceDisablesFinishCompareAndRollback()
    {
        var agent = new FakeAgentServices(AgentMode.Tune);
        agent.CurrentRevisionParentId = agent.OlderRevisionId;
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService, NotConnectedAgentProposalService>();
        StubFocusInterop();
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);

        AssertVisibleDisabledHint(page, "Finish run", UnavailableInStudio);
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Older"));
        AssertVisibleDisabledHint(page, "Compare versions", UnavailableInStudio);
        AssertVisibleDisabledHint(page, "Rollback", UnavailableInStudio);

        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = Assert.IsType<DeckFlow.Studio.Models.Agent.AgentWorkbenchSnapshot>(coordinator.GetSnapshot(runId));
        var revision = agent.OlderRevisionId.ToString();
        var timeout = TimeSpan.FromSeconds(10);
        await coordinator.FinishAsync(snapshot).WaitAsync(timeout);
        await coordinator.CompareAsync(snapshot, revision).WaitAsync(timeout);
        await coordinator.RollbackAsync(snapshot, revision).WaitAsync(timeout);
        Assert.Empty(coordinator.GetSnapshot(runId)!.Activity);
    }

    [Theory]
    [InlineData("Rollback", true)]
    [InlineData("Compare versions", true)]
    [InlineData("Accept", false)]
    [InlineData("Compare", false)]
    [InlineData("Request more observations", false)]
    public void DisconnectedActions_AfterDeadline_ShowDeadlineHint(string label, bool history)
    {
        var clock = UseDeadlineClock();
        var agent = new FakeAgentServices(AgentMode.Tune)
        {
            Deadline = clock.GetUtcNow().AddMinutes(10)
        };
        agent.CurrentRevisionParentId = agent.OlderRevisionId;
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService, NotConnectedAgentProposalService>();
        StubFocusInterop();
        clock.Advance(TimeSpan.FromMinutes(11));
        var page = OpenRun(agent.RunId.ToString());

        if (history)
        {
            ClickAndWait(FindButton(page, "History"));
            ClickAndWait(FindButton(page, "Older"));
        }
        else
        {
            OpenDisconnectedProposal(page, agent);
        }

        var hint = DescribeButton(page, label);
        Assert.DoesNotContain(UnavailableInStudio, hint.TextContent);
        Assert.Contains("The deadline passed at 00:10.", hint.TextContent);
    }

    [Fact]
    public void DisconnectedObservationAction_ObservationsSpent_ShowsObservationLimitHint()
    {
        UseDeadlineClock();
        var agent = new FakeAgentServices(AgentMode.Analyze)
        {
            ReportedBudget = new()
            {
                Observations = new() { Limit = 1, Used = 1, Exhausted = true },
                Proposals = new() { Limit = 3, Remaining = 3 },
                AcceptedRevisions = new() { Limit = 3, Remaining = 3 }
            }
        };
        Services.AddSingleton<IAgentRunService>(agent);
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());
        OpenDisconnectedProposal(page, agent);

        var hint = DescribeButton(page, "Request more observations");
        Assert.DoesNotContain(UnavailableInStudio, hint.TextContent);
        Assert.Contains("No observations left in this run.", hint.TextContent);
    }

    [Fact]
    public void DisconnectedProposalServiceDisablesSeededProposalActions()
    {
        var agent = new FakeAgentServices(AgentMode.Tune);
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService, NotConnectedAgentProposalService>();
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());
        OpenDisconnectedProposal(page, agent);

        AssertVisibleDisabledHint(page, "Accept", UnavailableInStudio);
        AssertVisibleDisabledHint(page, "Reject…", UnavailableInStudio);
        AssertVisibleDisabledHint(page, "Compare", UnavailableInStudio);
    }

    [Fact]
    public void DisconnectedProposalServiceDisablesAnalyzeCompareVersions()
    {
        var agent = new FakeAgentServices(AgentMode.Analyze);
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService, NotConnectedAgentProposalService>();
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindButton(page, "History"));

        AssertVisibleDisabledHint(page, "Compare versions", UnavailableInStudio);
    }

    private void OpenDisconnectedProposal(IRenderedComponent<AgentWorkbench> page, FakeAgentServices agent)
    {
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = coordinator.GetSnapshot(agent.RunId.ToString())!;
        var proposal = new DeckFlow.Studio.Models.Agent.AgentWorkbenchProposal(
            "proposal", agent.CurrentRevisionId.ToString(), agent.HistoricalRevisionId.ToString(),
            [], [], IsEligible: true, IsStale: false, DeckFlow.Studio.Models.Agent.AgentDisplayStatus.Pass, "Meets goals");
        GetPageField("_snapshot").SetValue(page.Instance, snapshot with { Proposals = [proposal] });
        ClickAndWait(FindProposalsButton(page));
    }

    /// <summary>Checks observation availability independently of the connected proposal service.</summary>
    [Fact]
    public async Task DisconnectedObservationServiceDisablesRequestOnEligibleProposal()
    {
        var agent = new FakeAgentServices(AgentMode.Tune);
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService>(agent);
        await SeedEligibleProposalAsync(agent);
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);
        ClickAndWait(FindProposalsButton(page));

        AssertVisibleDisabledHint(page, "Request more observations", UnavailableInStudio);
        Assert.False(FindButton(page, "Accept").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Reject…").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Compare").HasAttribute("disabled"));

        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = Assert.IsType<DeckFlow.Studio.Models.Agent.AgentWorkbenchSnapshot>(coordinator.GetSnapshot(runId));
        var activity = snapshot.Activity.ToArray();
        await coordinator.ObserveAsync(new()
        {
            RunId = agent.RunId,
            RevisionId = agent.CurrentRevisionId,
            Tool = AgentObservationTool.Analysis
        });
        Assert.Equal(activity, coordinator.GetSnapshot(runId)!.Activity.ToArray());
    }

    /// <summary>Checks that a finalized run cannot be finished again with a connected service.</summary>
    [Fact]
    public async Task FinalizedRunDisablesFinishWithConnectedProposalService()
    {
        var agent = Connect(AgentMode.Tune);
        agent.HasFinalRevision = true;
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);

        AssertVisibleDisabledHint(page, "Finish run", "already finished");

        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = Assert.IsType<DeckFlow.Studio.Models.Agent.AgentWorkbenchSnapshot>(coordinator.GetSnapshot(runId));
        await coordinator.FinishAsync(snapshot);
        Assert.Empty(agent.FinishCalls);
        Assert.Empty(coordinator.GetSnapshot(runId)!.Activity);
    }

    private static string AssertVisibleDisabledHint(IRenderedComponent<AgentWorkbench> page, string label, string fragment)
    {
        var hint = DescribeButton(page, label);
        Assert.Contains("disabled-control-hint", hint.ClassList);
        Assert.DoesNotContain("visually-hidden", hint.ClassList);
        Assert.Null(hint.Closest("[hidden], .visually-hidden"));
        Assert.Contains(fragment, hint.TextContent, StringComparison.OrdinalIgnoreCase);
        return hint.Id!;
    }

    /// <summary>Checks descriptions for disabled preview and setup actions.</summary>
    [Fact]
    public void DisabledSampleActionsHaveVisibleDescriptions()
    {
        var page = OpenRun("sample-tune");
        ClickAndWait(FindButton(page, "Chat"));
        AssertHint(page, "Send");
        AssertHint(page, "Finish run");
        ClickAndWait(FindButton(page, "History"));
        AssertHint(page, "Compare versions");
        AssertHint(page, "Rollback");
        ClickAndWait(FindProposalsButton(page));
        AssertHint(page, "Accept");
        AssertHint(page, "Reject…");
        AssertHint(page, "Compare");
        AssertHint(page, "Request explanation");
        var reasons = page.FindAll(".stage-actions button[disabled][aria-describedby]")
            .Where(button => button.Closest("[hidden]") is null)
            .Select(button => page.Find($"#{button.GetAttribute("aria-describedby")}")).DistinctBy(hint => hint.Id);
        Assert.Equal("Not connected to the agent",
            Assert.Single(reasons, hint => !hint.ClassList.Contains("visually-hidden")).TextContent.Trim());

        ClickAndWait(FindButton(page, "Run library"));
        ClickAndWait(FindButton(page, "New run"));
        AssertHint(page, "Draft deck");
        AssertHint(page, "Continue");
    }

    /// <summary>Checks the selected history row and Rollback share the history container.</summary>
    [Fact]
    public void HistoryMarksSelectedRevisionAndContainsRollback()
    {
        var page = OpenRun("sample-tune");
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Revision 01"));
        var history = page.Find(".revision-history-list");
        var selected = history.QuerySelector("li button[aria-pressed='true']");
        Assert.NotNull(selected);
        Assert.Contains("revision-selected", selected.ClassList);
        Assert.Contains("(Selected)", selected.TextContent);
        Assert.Contains("(Current)", history.TextContent);
        Assert.Contains("Rollback", history.TextContent);
    }

    /// <summary>Checks the accessible export panel, display label, and Escape behavior.</summary>
    [Fact]
    public void ExportShowsRevisionLabelAndClosesOnEscape()
    {
        StubFocusInterop();
        var agent = Connect(AgentMode.Analyze);
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindButton(page, "Export"));
        var panel = page.Find(".workbench-export");
        Assert.Equal("Export deck", panel.QuerySelector("h3")?.TextContent.Trim());
        Assert.Contains("Current · Status:", panel.TextContent);
        var panelWithoutPayload = (AngleSharp.Dom.IElement)panel.Clone(true);
        panelWithoutPayload.QuerySelector("textarea")!.Remove();
        var displayText = panelWithoutPayload.TextContent;
        Assert.DoesNotMatch(@"(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b", displayText);
        panel.KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(page.FindAll(".workbench-export"));
    }

    /// <summary>Checks that closing export restores focus to the button that opened it.</summary>
    /// <param name="escape">Whether to close with Escape.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportRestoresFocusToTrigger(bool escape)
    {
        const string focus = "Blazor._internal.domWrapper.focus";
        var invocation = JSInterop.SetupVoid(focus, _ => true);
        invocation.SetVoidResult();
        var page = OpenRun("sample-tune");
        ClickAndWait(FindButton(page, "Export"));
        Assert.Single(invocation.Invocations).Arguments[0]
            .ShouldBeElementReferenceTo(page.Find("#workbench-export-heading"));

        if (escape)
        {
            page.Find(".workbench-export").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        }
        else
        {
            ClickAndWait(FindButton(page, "Close"));
        }

        Assert.Empty(page.FindAll(".workbench-export"));
        Assert.Equal(2, invocation.Invocations.Count);
        // Why: bUnit renders this trigger with an empty element-reference attribute, so the reference cannot be matched to markup.
        var restored = Assert.IsType<Microsoft.AspNetCore.Components.ElementReference>(invocation.Invocations[focus][1].Arguments[0]);
        Assert.NotEqual(Assert.IsType<Microsoft.AspNetCore.Components.ElementReference>(invocation.Invocations[focus][0].Arguments[0]).Id, restored.Id);
    }

    /// <summary>Checks missing comparison values identify their sections.</summary>
    [Fact]
    public void ComparisonHasNoBareUnavailableParagraph()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Older"));
        ClickAndWait(FindButton(page, "Compare versions"));
        var comparison = page.Find("#workbench-stage article");
        Assert.Contains("not available for this comparison", comparison.TextContent);
        Assert.DoesNotContain(comparison.QuerySelectorAll("p"), paragraph => paragraph.TextContent.Trim() == "Unavailable.");
        Assert.Equal("Back to chat", Assert.Single(page.FindAll(".stage-actions .btn-primary")).TextContent.Trim());
        StubFocusInterop();
        ClickAndWait(FindButton(page, "Back to chat"));
        Assert.Equal("Chat", page.Find("#workbench-stage h2").TextContent);
    }

    private void StubFocusInterop()
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
    }

    private static void AssertHint(IRenderedComponent<AgentWorkbench> page, string label)
    {
        var button = page.FindAll("button").Single(element => element.TextContent.Trim() == label);
        Assert.True(button.HasAttribute("disabled"));
        var description = button.GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrWhiteSpace(description));
        var hint = page.Find($"#{description}");
        Assert.False(string.IsNullOrWhiteSpace(hint.TextContent));
        Assert.False(hint.HasAttribute("hidden"));
    }

    /// <summary>Checks that opening and closing export uses the already loaded revision.</summary>
    [Fact]
    public void ExportDeckDoesNotReadOrChangeRun()
    {
        StubFocusInterop();
        var agent = Connect(AgentMode.Analyze);
        var page = OpenRun(agent.RunId.ToString());
        var requests = agent.ReadRequests;

        ClickAndWait(FindButton(page, "Export"));

        Assert.True(page.Find(".workbench-export textarea").HasAttribute("readonly"));
        Assert.DoesNotContain("final", page.Find(".workbench-export").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("best", page.Find(".workbench-export").TextContent, StringComparison.OrdinalIgnoreCase);
        ClickAndWait(FindButton(page, "Close"));
        Assert.Empty(page.FindAll(".workbench-export"));
        Assert.Equal(requests, agent.ReadRequests);
        Assert.Empty(agent.AnalyzeComparisons);
        Assert.Empty(agent.FinishCalls);
    }

    /// <summary>Checks that export uses the selected revision decklist.</summary>
    [Fact]
    public void ExportUsesSelectedSampleRevision()
    {
        StubFocusInterop();
        var page = OpenRun("sample-tune");
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Revision 01"));
        ClickAndWait(FindButton(page, "Export"));

        var panel = page.Find(".workbench-export");
        Assert.Contains("Revision 01", panel.TextContent);
        Assert.Contains("Sample Creature A", panel.TextContent);
        Assert.DoesNotContain("Sample Creature B", panel.TextContent);
        Assert.Contains("Provisional", panel.TextContent);
    }

    /// <summary>Checks that a remembered Role choice is applied on the first render.</summary>
    [Fact]
    public void DeckGrouping_RememberedRole_RestoresRoleGrouping()
    {
        JSInterop.Setup<string>("sessionStorage.getItem", DeckGroupStorageKey).SetResult("Role");

        var page = OpenRun("sample-tune");

        Assert.Contains(page.FindAll("#workbench-deck .deck-group-heading"),
            heading => heading.TextContent == "Role not available (100)");
    }

    /// <summary>Checks that the switch updates both revision views and writes the choice to browser storage.</summary>
    [Fact]
    public void DeckGrouping_ChangedOnCurrentRevision_AppliesToBothRevisionViews()
    {
        StubFocusInterop();
        JSInterop.Setup<string>("sessionStorage.getItem", DeckGroupStorageKey).SetResult("invalid");
        var write = JSInterop.SetupVoid("sessionStorage.setItem", DeckGroupStorageKey, "Role");
        write.SetVoidResult();
        var page = OpenRun("sample-tune");
        const string groupBy = "#workbench-deck select[name=deck-group-mode]";
        const string headings = "#workbench-deck .deck-group-heading";

        Assert.Contains(page.FindAll(headings), heading => heading.TextContent == "Creature (2)");
        page.Find(groupBy).Change("Role");
        Assert.Single(write.Invocations);
        Assert.Contains(page.FindAll(headings), heading => heading.TextContent == "Role not available (100)");

        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Revision 01"));
        Assert.Contains("Sample Earlier Creature", page.Find("#workbench-deck").TextContent);
        Assert.Contains(page.FindAll(headings), heading => heading.TextContent == "Role not available (100)");

        ClickAndWait(FindProposalsButton(page));
        Assert.Contains("Sample Creature B", page.Find("#workbench-deck").TextContent);
        Assert.Contains(page.FindAll(headings), heading => heading.TextContent == "Role not available (100)");
    }

    /// <summary>Checks that the deck pane matches an earlier revision being exported.</summary>
    [Fact]
    public void ExportShowsSelectedRevisionDeckWithoutProposalMarkers()
    {
        StubFocusInterop();
        var page = OpenRun("sample-tune");
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Revision 01"));
        ClickAndWait(FindButton(page, "Export"));

        var deck = page.Find("#workbench-deck");
        Assert.Contains("Selected revision Revision 01. Run health shows the current revision.", deck.TextContent);
        Assert.Contains("Sample Earlier Creature", deck.TextContent);
        Assert.DoesNotContain("Sample Creature B", deck.TextContent);
        Assert.Empty(deck.QuerySelectorAll(".proposal-marker"));
        var exportText = page.Find(".workbench-export textarea").TextContent;
        Assert.Contains("Sample Earlier Creature", exportText);
        Assert.DoesNotContain("Sample Creature B", exportText);
    }

    /// <summary>Checks that exporting the current revision preserves the current deck pane.</summary>
    [Fact]
    public void ExportShowsCurrentDeckWhenNoEarlierRevisionIsSelected()
    {
        StubFocusInterop();
        var page = OpenRun("sample-tune");
        ClickAndWait(FindButton(page, "Export"));

        var deck = page.Find("#workbench-deck");
        Assert.Contains("Sample Creature B", deck.TextContent);
        Assert.DoesNotContain("Sample Earlier Creature", deck.TextContent);
        Assert.DoesNotContain("Selected revision", deck.TextContent);
        var markers = deck.QuerySelectorAll(".proposal-marker").Select(marker => marker.TextContent);
        Assert.Contains("← IN", markers);
        Assert.Contains("→ OUT", markers);
    }

    /// <summary>Checks the proposal default, same-run choice, and reset when another run loads.</summary>
    [Fact]
    public void ProposalViewDefaultsPerRunAndPreservesSameRunChoice()
    {
        var page = OpenRun("sample-tune");
        Assert.Equal("Proposal review", page.Find("#workbench-stage h2").TextContent);
        Assert.Equal("true", FindButton(page, "Proposal (1)").GetAttribute("aria-pressed"));

        ClickAndWait(FindButton(page, "Activity"));
        page.Render();
        Assert.Equal("Activity", page.Find("#workbench-stage h2").TextContent);

        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-analyze");
        page.WaitForAssertion(() =>
            Assert.Equal("Proposal review", page.Find("#workbench-stage h2").TextContent));
    }

    /// <summary>Checks that an empty proposal list has a distinct state.</summary>
    [Fact]
    public void ConnectedRunCanHaveNoProposals()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenRun(agent.RunId.ToString());
        Assert.Equal("Chat", page.Find("#workbench-stage h2").TextContent);
        Assert.Equal("Proposal (0)", FindProposalsButton(page).TextContent.Trim());
        ClickAndWait(FindProposalsButton(page));
        Assert.Contains("No proposals in this run yet.", page.Find("#workbench-stage").TextContent);
    }

    [Fact]
    public void ProposalReview_Empty_SaysProposalsAppearByThemselves()
    {
        var agent = Connect(AgentMode.Tune);
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindProposalsButton(page));

        var text = page.Find("#workbench-stage").TextContent;
        Assert.Contains("No proposals in this run yet. A proposal from the agent's session appears here by itself.", text);
    }

    /// <summary>Checks that every wizard pool option uses its shared display label.</summary>
    [Fact]
    public async Task CandidatePool_TuneOptions_UseSharedDisplayText()
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        Connect(AgentMode.Tune);
        var page = Render<AgentWorkbench>();
        ClickAndWait(FindButton(page, "New run"));
        await EditWizardSourceAsync(page).WaitAsync(WorkbenchLoadTimeout);
        ClickAndWait(FindButton(page, "Draft deck"));
        ClickAndWait(FindButton(page, "Continue"));

        var options = page.Find("option[value='OriginalOnly']").ParentElement!.QuerySelectorAll("option");
        Assert.Equal(4, options.Length);
        Assert.Equal("Choose a candidate pool", options[0].TextContent.Trim());
        Assert.True(options[0].HasAttribute("disabled"));
        Assert.All(options.Skip(1), option => Assert.Equal(
            AgentDisplayText.Format(Enum.Parse<AgentPoolMode>(option.GetAttribute("value")!)), option.TextContent.Trim()));
    }

    /// <summary>Checks that returning to History restores its selected deck after reviewing a proposal.</summary>
    [Fact]
    public void DeckFollowsStageWhileRememberingHistoricalRevision()
    {
        const string revision = "Revision 01";
        const string historicalCard = "Sample Earlier Creature";
        var page = OpenRun("sample-tune");
        const string deck = "#workbench-deck";
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, revision));

        ClickAndWait(FindProposalsButton(page));

        var markers = page.FindAll(deck + " .proposal-marker").Select(marker => marker.TextContent);
        Assert.Contains("← IN", markers);
        Assert.Contains("→ OUT", markers);
        Assert.Contains(page.FindAll(deck + " .deck-card-button"),
            button => button.TextContent.Contains("Sample Creature B", StringComparison.Ordinal));
        Assert.DoesNotContain(page.FindAll(deck + " .deck-card-button"),
            button => button.TextContent.Contains(historicalCard, StringComparison.Ordinal));
        Assert.DoesNotContain("Selected revision", page.Find(deck).TextContent);

        ClickAndWait(FindButton(page, "Chat"));

        Assert.Contains("← IN", page.FindAll(deck + " .proposal-marker").Select(marker => marker.TextContent));
        Assert.DoesNotContain("Selected revision", page.Find(deck).TextContent);

        ClickAndWait(FindButton(page, "History"));

        Assert.Contains(historicalCard, page.Find(deck).TextContent);
        Assert.DoesNotContain("Sample Creature B", page.Find(deck).TextContent);
        Assert.Contains($"Selected revision {revision}. Run health shows the current revision.", page.Find(deck).TextContent);
        Assert.Empty(page.FindAll(deck + " .proposal-marker"));
    }

    /// <summary>Checks that the disabled explanation describes the run's connection state.</summary>
    /// <param name="connected">Whether the run uses the connected service.</param>
    /// <param name="reason">Expected explanation hint.</param>
    [Theory]
    [InlineData(true, "Action unavailable for this run.")]
    [InlineData(false, "Not connected to the agent")]
    public async Task DisabledExplanationUsesRunAvailabilityReason(bool connected, string reason)
    {
        var runId = "sample-tune";
        if (connected)
        {
            var agent = Connect(AgentMode.Tune);
            var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
            runId = agent.RunId.ToString();
            await coordinator.LoadAsync(runId);
            await coordinator.PreviewAsync(new()
            {
                RunId = agent.RunId,
                ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
            });
        }

        var page = OpenRun(runId);
        var explanation = FindButton(page, "Request explanation");
        Assert.True(explanation.HasAttribute("disabled"));
        Assert.Equal(reason, page.Find($"#{explanation.GetAttribute("aria-describedby")}").TextContent.Trim());
    }

    /// <summary>Checks that leaving a comparison focuses the dock for the restored view.</summary>
    /// <param name="fromProposal">Whether the comparison was opened from Proposal.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackFromComparisonFocusesRestoredViewDock(bool fromProposal)
    {
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true);
        focus.SetVoidResult();
        var agent = Connect(AgentMode.Analyze);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        await coordinator.LoadAsync(runId);
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });

        var page = OpenRun(runId);
        if (fromProposal)
        {
            ClickAndWait(FindButton(page, "Compare"));
        }
        else
        {
            ClickAndWait(FindButton(page, "History"));
            ClickAndWait(FindButton(page, "Older"));
            ClickAndWait(FindButton(page, "Compare versions"));
        }

        Assert.Empty(focus.Invocations);
        ClickAndWait(FindButton(page, fromProposal ? "Back to proposal" : "Back to chat"));

        Assert.Equal("true", (fromProposal ? FindProposalsButton(page) : FindButton(page, "Chat")).GetAttribute("aria-pressed"));
        Assert.Single(focus.Invocations);
    }

    /// <summary>Checks that the stage renders after a disconnected dock focus call.</summary>
    [Fact]
    public async Task BackFromComparisonKeepsStageVisibleWhenDockFocusDisconnects()
    {
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true);
        focus.SetException(new Microsoft.JSInterop.JSDisconnectedException("The circuit disconnected."));
        var agent = Connect(AgentMode.Analyze);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        await coordinator.LoadAsync(runId);
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });

        var page = OpenRun(runId);
        ClickAndWait(FindButton(page, "Compare"));
        Assert.Empty(focus.Invocations);

        ClickAndWait(FindButton(page, "Back to proposal"));

        Assert.Single(focus.Invocations);
        Assert.Equal("Proposal review", page.Find("#workbench-stage-heading").TextContent);
    }

    /// <summary>Moves focus to the stored-decision message when a proposal decision succeeds.</summary>
    /// <param name="reject">Whether to reject the proposal.</param>
    /// <param name="succeeds">Whether the service completes the decision successfully.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task DecisionFocusesProposalDockOnlyWhenControlIsRemoved(bool reject, bool succeeds)
    {
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true);
        focus.SetVoidResult();
        using var emptyRunRoot = new TestDraftDirectory(null);
        Services.AddStoreBackedAgentWorkbench(emptyRunRoot.Path);
        var agent = Connect(AgentMode.Tune);
        agent.RejectSucceeds = succeeds;
        agent.PreviewEvaluation = new() { Decision = AgentEvaluationDecision.Accepted, Reason = "Evaluation accepted" };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var runId = agent.RunId.ToString();
        await coordinator.LoadAsync(runId);
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = agent.CurrentRevisionId }
        });

        var page = OpenRun(runId);
        if (reject)
        {
            ClickAndWait(FindButton(page, "Reject…"));
            page.Find(".stage-actions input[required]").Input("Keep the current deck");
        }

        var focusCount = focus.Invocations.Count;
        var label = reject ? "Reject" : "Accept";
        var decision = FindButton(page, label);
        Assert.False(decision.HasAttribute("disabled"));
        ClickAndWait(decision);

        Assert.Equal("true", FindProposalsButton(page).GetAttribute("aria-pressed"));
        Assert.Equal(!succeeds, page.FindAll(".stage-actions button").Any(button => button.TextContent.Trim() == label));
        Assert.Equal(focusCount + (succeeds ? 1 : 0), focus.Invocations.Count);
        if (reject && !succeeds)
        {
            Assert.Equal("Keep the current deck", page.Find(".stage-actions input[required]").GetAttribute("value"));
        }
        else if (succeeds)
        {
            AssertLastDecisionFocused(page, focus.Invocations.Last().Arguments[0]);
            Assert.Empty(page.FindAll(".proposal-rejection-draft"));
        }
    }

    /// <summary>Checks that an explicit run link takes precedence over the remembered run.</summary>
    [Fact]
    public void ExplicitRunOverridesRememberedRun()
    {
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        session.LastRunId = "sample-tune";

        var page = OpenRun("sample-analyze");

        page.WaitForAssertion(() => Assert.Equal("Sample Analyze run", page.Find("h1").TextContent.Trim()));
        Assert.Equal("sample-analyze", session.LastRunId);
    }

    [Fact]
    public async Task DeadlineTimer_ClockAdvances_UpdatesDurationWithoutReadingStatus()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var limit = TimeSpan.FromHours(4);
        var reported = TimeSpan.FromSeconds(2);
        agent.Deadline = clock.GetUtcNow() + limit;
        agent.ReportedBudget = new()
        {
            Observations = new(),
            Proposals = new(),
            AcceptedRevisions = new(),
            DurationLimit = limit,
            DurationUsed = reported,
            DurationRemaining = limit - reported
        };
        clock.Advance(reported);
        var page = OpenRun(agent.RunId.ToString());
        await page.InvokeAsync(() => typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(page.Instance, null));
        const string duration = ".run-health .budget-values";
        Assert.Contains("3 h 59 m left", page.FindComponent<RunHeader>().Markup);
        Assert.Contains("0:00:02 / 4:00:00 used", page.FindAll(duration).Last().TextContent);
        var statusReads = agent.StatusRequests;

        await page.InvokeAsync(() => clock.Advance(TimeSpan.FromMinutes(1)));

        page.WaitForAssertion(() => Assert.Contains("3 h 58 m left", page.FindComponent<RunHeader>().Markup));
        Assert.Equal(statusReads, agent.StatusRequests);
        page.WaitForAssertion(() =>
            Assert.Contains("0:01:02 / 4:00:00 used", page.FindAll(duration).Last().TextContent));
    }

    [Fact]
    public async Task DeadlineTimer_AnalyzeComparePreservesLiveDurationAndLowState()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Analyze);
        SetStaleDuration(agent, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromSeconds(30));
        var page = OpenRun(agent.RunId.ToString());
        await page.InvokeAsync(() => typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(page.Instance, null));
        await page.InvokeAsync(() => clock.Advance(TimeSpan.FromHours(3.5)));
        ClickAndWait(FindButton(page, "History"));

        const string expected = "3:30:30 / 4:00:00 used · 0:29:30 remaining · Low";
        Assert.Contains(expected, page.FindAll(".run-health .budget-values").Last().TextContent);
        var statusReads = agent.StatusRequests;
        ClickAndWait(FindButton(page, "Compare versions"));

        Assert.Equal(agent.RunId, Assert.Single(agent.AnalyzeComparisons));
        Assert.Equal(statusReads, agent.StatusRequests);
        Assert.Contains(expected, page.FindAll(".run-health .budget-values").Last().TextContent);
        Assert.Contains(page.FindAll(".run-health .health-pill"),
            pill => pill.TextContent == "Duration 3:30:30 / 4:00:00");
    }

    [Fact]
    public void DeadlineTimer_FirstRenderUsesLiveDurationFromDeadline()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        SetStaleDuration(agent, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromMinutes(10));

        var page = OpenRun(agent.RunId.ToString());

        Assert.Contains("0:10:00 / 4:00:00 used · 3:50:00 remaining",
            page.FindAll(".run-health .budget-values").Last().TextContent);
    }

    [Fact]
    public void DeadlineTimer_FirstRenderAfterDeadlineShowsExhaustedDuration()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.ReportedState = AgentWorkbenchRunState.Active;
        SetStaleDuration(agent, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromHours(4).Add(TimeSpan.FromMinutes(1)));

        var page = OpenRun(agent.RunId.ToString());

        var duration = Assert.Single(page.FindAll(".run-health .budget-row"),
            row => row.QuerySelector(".budget-label")?.TextContent == "Duration");
        Assert.Equal("4:00:00 / 4:00:00 used · 0:00:00 remaining · Exhausted",
            duration.QuerySelector(".budget-values")?.TextContent);
    }

    [Fact]
    public async Task DeadlineTimer_HeaderMinuteBoundaryAlsoRefreshesDuration()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        SetStaleDuration(agent, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromSeconds(30));
        var page = OpenRun(agent.RunId.ToString());
        await page.InvokeAsync(() => typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(page.Instance, null));
        Assert.Contains("3 h 59 m left", page.FindComponent<RunHeader>().Markup);
        Assert.Contains("0:00:30 / 4:00:00 used", page.FindAll(".run-health .budget-values").Last().TextContent);
        var statusReads = agent.StatusRequests;

        await page.InvokeAsync(() => clock.Advance(TimeSpan.FromSeconds(30)));
        Assert.Contains("3 h 59 m left", page.FindComponent<RunHeader>().Markup);

        // The header changes when remaining time drops below an exact minute.
        await page.InvokeAsync(() => clock.Advance(TimeSpan.FromTicks(1)));

        Assert.Contains("3 h 58 m left", page.FindComponent<RunHeader>().Markup);
        Assert.Contains("0:01:00 / 4:00:00 used", page.FindAll(".run-health .budget-values").Last().TextContent);
        Assert.Equal(statusReads, agent.StatusRequests);
    }

    [Fact]
    public async Task DeadlineTimer_HeaderMinuteBoundaryRefreshesDurationWhileFirstActionPollPending()
    {
        using var run = new FirstActionRun(Services);
        run.QueueStatus(used: 0);
        run.Clock.Advance(TimeSpan.FromSeconds(58));
        var page = OpenRun(run.State.RunId.ToString());
        var pollAt = run.Clock.GetUtcNow() + TimeSpan.FromSeconds(5);

        Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
        Assert.True(run.Clock.IsTimerArmedAt(pollAt));
        Assert.Contains("4 m left", page.FindComponent<RunHeader>().Markup);
        Assert.Contains("0:00:58 / 0:05:00 used", page.FindAll(".run-health .budget-values").Last().TextContent);

        await page.InvokeAsync(() => run.Clock.Advance(TimeSpan.FromSeconds(2) + TimeSpan.FromTicks(1)));

        Assert.Contains("3 m left", page.FindComponent<RunHeader>().Markup);
        Assert.Contains("0:01:00 / 0:05:00 used", page.FindAll(".run-health .budget-values").Last().TextContent);
        Assert.Equal(WaitingForAction, WaitingLine(page).TextContent);
        Assert.True(run.Clock.IsTimerArmedAt(pollAt));
    }

    private static void SetStaleDuration(FakeAgentServices agent, DateTimeOffset startedAt)
    {
        var limit = TimeSpan.FromHours(4);
        var reported = TimeSpan.FromSeconds(30);
        agent.Deadline = startedAt + limit;
        agent.ReportedBudget = new()
        {
            Observations = new(),
            Proposals = new(),
            AcceptedRevisions = new(),
            DurationLimit = limit,
            DurationUsed = reported,
            DurationRemaining = limit - reported
        };
    }

    /// <summary>Checks deadline transitions with a manual clock and a loaded proposal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeadlineTimer_ClockReachesDeadline_DisablesActionsWithoutReadingStatus(bool setupVisible)
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var delay = TimeSpan.FromMinutes(10);
        var deadline = clock.GetUtcNow() + delay;
        agent.Deadline = deadline;
        var available = new AgentBudgetCounterSnapshot { Limit = 10, Remaining = 10 };
        agent.ReportedBudget = new() { Observations = available, Proposals = available, AcceptedRevisions = available };
        await SeedEligibleProposalAsync(agent);
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true);
        focus.SetVoidResult();
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        if (setupVisible)
        {
            session.SetupVisible = true;
            session.Draft = (new AgentRunDraftState(), 2);
        }

        var page = OpenRun(agent.RunId.ToString());
        await page.InvokeAsync(() => typeof(AgentWorkbench).GetMethod("StopFirstActionTimer", PageMembers)!.Invoke(page.Instance, null));
        Assert.Equal(setupVisible, session.SetupVisible);
        Assert.True(clock.IsTimerArmedAt(deadline));
        var statusReads = agent.StatusRequests;
        Assert.Empty(page.FindAll(".run-limit-banner"));
        Assert.Contains("Budget ok", page.Markup);
        Assert.False(FindButton(page, "Accept").HasAttribute("disabled"));

        await page.InvokeAsync(() => clock.Advance(delay - TimeSpan.FromTicks(1)));
        Assert.Empty(page.FindAll(".run-limit-banner"));
        Assert.False(FindButton(page, "Accept").HasAttribute("disabled"));

        var focusCalls = focus.Invocations.Count;
        await page.InvokeAsync(() => clock.Advance(TimeSpan.FromTicks(1)));

        Assert.Equal("Deadline passed", page.Find(".run-limit-banner h2").TextContent);
        Assert.True(FindButton(page, "Accept").HasAttribute("disabled"));
        Assert.True(FindButton(page, "Request more observations").HasAttribute("disabled"));
        Assert.True(FindButton(page, "Compare").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Reject…").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Finish run").HasAttribute("disabled"));
        Assert.DoesNotContain("Budget ok", page.Markup);
        Assert.Equal(statusReads, agent.StatusRequests);
        Assert.Equal(focusCalls, focus.Invocations.Count);
        const string deadlineReason = "The deadline passed at 00:10.";
        AssertLimitHint(page, "Accept", deadlineReason);
        var compareHint = AssertLimitHint(page, "Compare", deadlineReason);
        Assert.Equal(compareHint, AssertLimitHint(page, "Request more observations", deadlineReason));

        ClickAndWait(FindButton(page, "Reject…"));
        agent.RejectSucceeds = true;
        const string rationale = "Keep the current revision";
        page.Find(".stage-actions input[required][maxlength=2048]").Input(rationale);
        Assert.False(FindButton(page, "Reject").HasAttribute("disabled"));
        ClickAndWait(FindButton(page, "Reject"));
        Assert.Equal(rationale, Assert.Single(agent.RejectRequests).Rationale);

        ClickAndWait(FindButton(page, "Chat"));
        AssertVisibleDisabledHint(page, "Send", UnavailableInStudio);

        ClickAndWait(FindButton(page, "History"));
        Assert.Contains("The deadline passed at 00:10.", page.Find("#workbench-compare-hint").TextContent);
        ClickAndWait(FindButton(page, "Older"));
        Assert.True(FindButton(page, "Compare versions").HasAttribute("disabled"));
        AssertHint(page, "Rollback");
        Assert.Equal("The deadline passed at 00:10.", page.Find("#workbench-rollback-hint").TextContent.Trim());
        ClickAndWait(FindButton(page, "Export"));
        Assert.False(page.Find("a[download='decklist.txt']").HasAttribute("aria-describedby"));
    }

    /// <summary>Checks reading and starting over from both reported limit states.</summary>
    [Theory]
    [InlineData(AgentWorkbenchRunState.DeadlineExpired, "Deadline passed")]
    [InlineData(AgentWorkbenchRunState.BudgetExhausted, "Budget exhausted")]
    public async Task RunLimitBanner_ReportedLimit_PreservesReadingAndOpensSetup(AgentWorkbenchRunState state, string title)
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.Deadline = clock.GetUtcNow().AddHours(1);
        await SeedEligibleProposalAsync(agent);
        agent.ReportedState = state;
        if (state == AgentWorkbenchRunState.BudgetExhausted)
        {
            agent.ReportedBudget = new()
            {
                Observations = new(),
                Proposals = new() { Limit = 1, Used = 1, Exhausted = true },
                AcceptedRevisions = new() { Limit = 1, Used = 1, Exhausted = true }
            };
        }

        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());
        Assert.Equal(title, page.Find(".run-limit-banner h2").TextContent);
        Assert.False(FindButton(page, "Finish run").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Reject…").HasAttribute("disabled"));
        Assert.NotNull(page.Find("#workbench-deck"));
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Older"));
        ClickAndWait(FindButton(page, "Export"));
        Assert.NotNull(page.Find("a[download='decklist.txt']"));

        var statusReads = agent.StatusRequests;
        ClickAndWait(page.Find(".run-limit-banner button"));
        Assert.EndsWith("/agent-workbench", Services.GetRequiredService<NavigationManager>().Uri);
        var library = Render<AgentWorkbench>();
        Assert.Contains("Step 1 of 4", library.Markup);
        Assert.Empty(library.FindAll(".run-limit-banner"));
        Assert.Equal(statusReads, agent.StatusRequests);
        ClickAndWait(FindButton(library, "Cancel"));
        Assert.Equal(title, OpenRun(agent.RunId.ToString()).Find(".run-limit-banner h2").TextContent);
    }

    [Theory]
    [InlineData(50_000)]
    [InlineData(1)]
    public async Task DeadlineTimer_FiresEarly_RearmsUntilDeadline(int remainingTicks)
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        // Why: RunHeader can schedule a refresh at the deadline. Stub it to isolate the page timer.
        ComponentFactories.AddStub<RunHeader>();
        var delay = TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(13);
        var remaining = TimeSpan.FromTicks(remainingTicks);
        var deadline = clock.GetUtcNow() + delay;
        agent.Deadline = deadline;
        var available = new AgentBudgetCounterSnapshot
        {
            Limit = 10,
            Remaining = 10
        };
        agent.ReportedBudget = new()
        {
            Observations = available,
            Proposals = available,
            AcceptedRevisions = available
        };
        await SeedEligibleProposalAsync(agent);
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());

        await page.InvokeAsync(() => clock.Advance(delay - remaining));
        Assert.True(clock.IsTimerArmedAt(deadline));
        await page.InvokeAsync(() => clock.FireOneShotTimerAt(deadline));

        Assert.Empty(page.FindAll(".run-limit-banner"));
        Assert.False(FindButton(page, "Accept").HasAttribute("disabled"));
        var rearmDelay = remainingTicks == 1 ? TimeSpan.FromMilliseconds(1) : remaining;
        Assert.True(clock.IsTimerArmedAt(deadline - remaining + rearmDelay));

        await page.InvokeAsync(() => clock.Advance(rearmDelay));

        Assert.Equal("Deadline passed", page.Find(".run-limit-banner h2").TextContent);
        AssertLimitHint(page, "Accept", "The deadline passed at 00:10.");
    }

    [Fact]
    public void RunLimitBanner_DistinctStoredRunOutTimes_ShowsEachTimeInItsCounterSentence()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Services.AddStoreBackedAgentWorkbench(root.FullName);
            var clock = UseDeadlineClock();
            var agent = Connect(AgentMode.Tune);
            var startedAt = clock.GetUtcNow();
            var deadline = startedAt.AddMinutes(10);
            agent.Deadline = deadline;
            agent.ReportedState = AgentWorkbenchRunState.BudgetExhausted;
            var spent = new AgentBudgetCounterSnapshot
            {
                Limit = 1,
                Used = 1,
                Exhausted = true
            };
            agent.ReportedBudget = new()
            {
                Observations = new(),
                Proposals = spent,
                AcceptedRevisions = spent
            };

            var store = new AgentRunStore(
                root.FullName, Services.GetRequiredService<IAgentRunRootProbe>(), clock, retryCount: 0);
            var initial = new AgentDeckRevision
            {
                RevisionId = Guid.NewGuid(),
                DeckHash = Guid.NewGuid().ToString("D"),
                IntentRevisionId = Guid.NewGuid(),
                CreatedAt = startedAt
            };
            var spec = new AgentRunSpec
            {
                RunId = agent.RunId,
                Mode = AgentMode.Tune,
                InitialDeckHash = initial.DeckHash,
                Authorization = new()
                {
                    AuthorizedBy = AgentAuthority.User,
                    RunFamilyId = agent.RunId,
                    Mode = AgentMode.Tune,
                    InputHash = initial.DeckHash,
                    KnowledgeSource = AgentProvider.ProductionCategories,
                    Budget = new()
                    {
                        Limits = new()
                        {
                            Observations = 1,
                            Proposals = 1,
                            AcceptedRevisions = 1,
                            Duration = deadline - startedAt
                        },
                        StartedAt = startedAt,
                        Deadline = deadline
                    }
                }
            };
            Assert.Null(store.Create(spec, initial).Error);

            var runId = agent.RunId.ToString();
            clock.Advance(TimeSpan.FromMinutes(1));
            var revision = initial with
            {
                RevisionId = agent.CurrentRevisionId,
                BaseRevisionId = initial.RevisionId,
                DeckHash = Guid.NewGuid().ToString("D"),
                CreatedAt = clock.GetUtcNow()
            };
            Assert.Null(store.Apply(runId, initial.RevisionId, revision).Error);
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Null(store.Reserve(runId, AgentOperation.Preview).Error);

            var page = OpenRun(runId);

            Assert.Equal("Proposals ran out at 00:02. Accepted revisions ran out at 00:01.",
                page.Find(".run-limit-banner p").TextContent.Trim());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DeadlineTimer_DeadlineExceedsTimerRange_RearmsAfterMaximumDelay()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var maximumDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        var clampedDeadline = clock.GetUtcNow() + maximumDelay;
        var deadline = clampedDeadline.AddMinutes(10);
        agent.Deadline = deadline;
        var page = OpenRun(agent.RunId.ToString());

        Assert.True(clock.IsTimerArmedAt(clampedDeadline));
        Assert.False(clock.IsTimerArmedAt(deadline));

        await page.InvokeAsync(() => clock.FireOneShotTimerAt(clampedDeadline));
        Assert.True(clock.IsTimerArmedAt(clampedDeadline));
        Assert.False(clock.IsTimerArmedAt(deadline));

        await page.InvokeAsync(() => clock.Advance(maximumDelay));

        Assert.False(clock.IsTimerArmedAt(clampedDeadline));
        Assert.True(clock.IsTimerArmedAt(deadline));
        Assert.Empty(page.FindAll(".run-limit-banner"));
    }

    /// <summary>Checks that disposal ends deadline updates.</summary>
    [Fact]
    public async Task DeadlineTimer_PageDisposed_DisarmsDeadline()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var delay = TimeSpan.FromMinutes(10);
        var deadline = clock.GetUtcNow() + delay;
        agent.Deadline = deadline;
        OpenRun(agent.RunId.ToString());
        Assert.True(clock.IsTimerArmedAt(deadline));

        await this.DisposeComponentsOnDispatcherAsync();

        Assert.False(clock.IsTimerArmedAt(deadline));
        Assert.Null(Record.Exception(() => clock.Advance(delay + TimeSpan.FromTicks(1))));
    }

    [Fact]
    public async Task RunHeader_RefreshFiresJustBeforeExpiry_RearmsOnceWithMinimumDelay()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var delay = TimeSpan.FromSeconds(10);
        var deadline = clock.GetUtcNow() + delay;
        agent.Deadline = deadline;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = await coordinator.LoadAsync(agent.RunId.ToString());
        var header = Render<RunHeader>(parameters => parameters.Add(component => component.Snapshot, snapshot!));
        var earlyBy = TimeSpan.FromTicks(1);

        await header.InvokeAsync(() => clock.Advance(delay - earlyBy));
        await header.InvokeAsync(() => clock.FireOneShotTimerAt(deadline));
        var renders = header.RenderCount;
        var rearmedUntil = deadline - earlyBy + TimeSpan.FromMilliseconds(1);
        Assert.True(clock.IsTimerArmedAt(rearmedUntil));

        await header.InvokeAsync(() => clock.Advance(earlyBy));
        Assert.Equal(renders, header.RenderCount);

        await header.InvokeAsync(() => clock.Advance(TimeSpan.FromMilliseconds(1) - earlyBy));
        Assert.Equal(renders + 1, header.RenderCount);
        Assert.Contains("Ended 00:00", header.Markup);
        Assert.False(clock.IsTimerArmedAt(rearmedUntil));
    }

    [Theory]
    [InlineData("_deadlineSnapshot")]
    [InlineData("_snapshot")]
    [InlineData("_disposed")]
    public async Task RefreshDeadlineAsync_CallbackIsStale_DoesNotReadClock(string guardFieldName)
    {
        ComponentFactories.AddStub<RunHeader>();
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var deadline = clock.GetUtcNow().AddHours(1);
        agent.Deadline = deadline;
        var page = OpenRun(agent.RunId.ToString());
        var component = page.Instance;
        var snapshot = GetPageField("_snapshot").GetValue(component);
        var guardField = GetPageField(guardFieldName);
        var original = guardField.GetValue(component);
        var reads = 0;
        clock.OnReadUtcNow = () => reads++;
        Task callback = Task.CompletedTask;

        try
        {
            await page.InvokeAsync(() =>
            {
                // Queue the callback while the renderer is busy so the guard changes before its work starts.
                callback = Task.Run<Task>(() => InvokePageTask(component, "RefreshDeadlineAsync", snapshot, deadline))
                    .GetAwaiter().GetResult();
                Assert.False(callback.IsCompleted);
                guardField.SetValue(component, guardFieldName == "_disposed" ? true : null);

                if (guardFieldName == "_disposed")
                {
                    var afterDisposal = Task.Run<Task>(() => InvokePageTask(component, "RefreshDeadlineAsync", snapshot, deadline))
                        .GetAwaiter().GetResult();
                    Assert.True(afterDisposal.IsCompletedSuccessfully);
                }
            });
            await callback;
            Assert.Equal(0, reads);
            Assert.True(clock.IsTimerArmedAt(deadline));
        }
        finally
        {
            guardField.SetValue(component, original);
            clock.OnReadUtcNow = null;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshDeadlineAsync_CallbackThrows_SuppressesExceptionOnlyAfterDisposal(bool dispose)
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var deadline = clock.GetUtcNow().AddHours(1);
        agent.Deadline = deadline;
        var page = OpenRun(agent.RunId.ToString());
        var component = page.Instance;
        var snapshot = GetPageField("_snapshot").GetValue(component);
        var expected = new ObjectDisposedException("deadline");
        clock.OnReadUtcNow = () =>
        {
            if (dispose)
            {
                component.Dispose();
            }

            throw expected;
        };

        try
        {
            var actual = await Record.ExceptionAsync(() => InvokePageTask(component, "RefreshDeadlineAsync", snapshot, deadline));
            Assert.Same(dispose ? null : expected, actual);
        }
        finally
        {
            clock.OnReadUtcNow = null;
        }
    }

    private static Task StopFeedPollerAsync(IRenderedComponent<AgentWorkbench> page) =>
        page.InvokeAsync(() =>
        {
            typeof(AgentWorkbench).GetMethod("StopFeedPoller", PageMembers)!.Invoke(page.Instance, null);
        });

    private const System.Reflection.BindingFlags PageMembers =
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

    private static System.Reflection.FieldInfo GetPageField(string name) =>
        typeof(AgentWorkbench).GetField(name, PageMembers)!;

    internal static void AssertLastDecisionFocused(IRenderedComponent<AgentWorkbench> page, object? focusArgument)
    {
        var target = Assert.Single(page.FindAll(".last-decision"));
        Assert.Equal("-1", target.GetAttribute("tabindex"));

        // bUnit can leave the DOM reference attribute empty after a render.
        var component = page.FindComponents<LastDecisionLine>().SingleOrDefault();
        var expected = component?.Instance.Element
            ?? Assert.IsType<ElementReference>(GetPageField("_storedDecisionFallback").GetValue(page.Instance));
        var actual = Assert.IsType<ElementReference>(focusArgument);
        Assert.False(string.IsNullOrEmpty(actual.Id));
        Assert.Equal(expected.Id, actual.Id);
    }

    private static Task InvokePageTask(AgentWorkbench page, string name, params object?[] arguments) =>
        (Task)typeof(AgentWorkbench).GetMethod(name, PageMembers)!.Invoke(page, arguments)!;

    [Fact]
    public async Task DeadlineTimer_FinalizedRun_DisablesComparisonAtDeadline()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.HasFinalRevision = true;
        agent.CurrentRevisionParentId = agent.OlderRevisionId;
        var delay = TimeSpan.FromHours(1);
        agent.Deadline = clock.GetUtcNow() + delay;
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());

        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Older"));
        Assert.False(FindButton(page, "Compare versions").HasAttribute("disabled"));

        await page.InvokeAsync(() => clock.Advance(delay));

        AssertLimitHint(page, "Compare versions", "The deadline passed at 01:00.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeadlineTimer_RunNoLongerLoaded_DoesNotRearmExpiredSnapshot(bool finalized)
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.HasFinalRevision = finalized;
        var delay = TimeSpan.FromMinutes(10);
        var deadline = clock.GetUtcNow() + delay;
        agent.Deadline = deadline;
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);
        Assert.True(clock.IsTimerArmedAt(deadline));

        agent.StatusMissing = true;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        Assert.Null(await coordinator.LoadAsync(runId));
        Assert.Null(coordinator.GetSnapshot(runId));

        var timer = typeof(AgentWorkbench).GetField("_deadlineTimer",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => clock.Advance(delay));
        Assert.False(clock.IsTimerArmedAt(deadline));
        Assert.Null(timer.GetValue(page.Instance));

        page.Render();
        Assert.False(clock.IsTimerArmedAt(deadline));
        Assert.Null(timer.GetValue(page.Instance));
        Assert.NotNull(page.Find(".workspace"));
    }

    /// <summary>Checks one spent counter and the priority of a limit over stale-revision hints.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ProposalActions_SpentRevisionsOrStaleCandidate_ShowsOnlyApplicableReasons(bool stale, bool spent)
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.Deadline = clock.GetUtcNow().AddHours(1);
        agent.ReportedBudget = new()
        {
            Observations = new() { Limit = 3, Remaining = 3 },
            Proposals = new() { Limit = 3, Remaining = 3 },
            AcceptedRevisions = new() { Limit = 1, Used = spent ? 1 : 0, Remaining = spent ? 0 : 1, Exhausted = spent }
        };
        await SeedEligibleProposalAsync(agent, stale);
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindProposalsButton(page));

        Assert.Empty(page.FindAll(".run-limit-banner"));
        Assert.False(FindButton(page, "Reject…").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Finish run").HasAttribute("disabled"));
        if (!spent)
        {
            Assert.Equal("Action unavailable for this proposal.", DescribeButton(page, "Compare").TextContent.Trim());
            AssertLimitHint(page, "Accept", StaleProposalReason(page,
                Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(agent.RunId.ToString())!));
            Assert.Contains("visually-hidden", DescribeButton(page, "Compare").ClassList);
            Assert.False(FindButton(page, "Request more observations").HasAttribute("disabled"));
            return;
        }

        const string reason = "No accepted revisions left in this run.";
        AssertLimitHint(page, "Accept", reason);
        var compareHint = AssertLimitHint(page, "Compare", reason);
        Assert.Equal(compareHint, AssertLimitHint(page, "Request more observations", reason));
        Assert.Equal(2, page.FindAll(".stage-actions [id]").Count(element => element.TextContent.Trim() == reason));
        Assert.DoesNotContain("No proposal is eligible to accept.", page.Markup);

        ClickAndWait(FindButton(page, "History"));
        AssertLimitHint(page, "Compare versions", reason);
        ClickAndWait(FindButton(page, "Older"));
        AssertLimitHint(page, "Rollback", reason);
    }

    /// <summary>Checks that preview actions retain their existing explanation.</summary>
    [Fact]
    public void ProposalActions_PreviewRun_RetainsExistingHints()
    {
        UseDeadlineClock();
        var page = OpenRun("sample-tune");
        ClickAndWait(FindProposalsButton(page));

        Assert.Empty(page.FindAll(".run-limit-banner"));
        AssertLimitHint(page, "Accept", "Not connected to the agent");
        Assert.Equal("Not connected to the agent", DescribeButton(page, "Compare").TextContent.Trim());
        Assert.Equal("Not connected to the agent", DescribeButton(page, "Request more observations").TextContent.Trim());
    }

    /// <summary>Checks that a render uses one limit state and dispatch uses a fresh one.</summary>
    [Fact]
    public async Task Render_ClockCrossesDeadlineOnSecondRead_KeepsRenderConsistentAndRefusesDispatch()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var delay = TimeSpan.FromMinutes(10);
        agent.Deadline = clock.GetUtcNow() + delay;
        var available = new AgentBudgetCounterSnapshot { Limit = 10, Remaining = 10 };
        agent.ReportedBudget = new() { Observations = available, Proposals = available, AcceptedRevisions = available };
        await SeedEligibleProposalAsync(agent);
        StubFocusInterop();
        clock.Advance(delay - TimeSpan.FromTicks(1));
        var page = OpenRun(agent.RunId.ToString());
        var reads = 0;
        clock.OnReadUtcNow = () =>
        {
            if (Interlocked.Increment(ref reads) == 2)
            {
                clock.Advance(TimeSpan.FromTicks(1));
            }
        };

        await page.InvokeAsync(() =>
        {
            page.Render();
            Assert.Empty(page.FindAll(".run-limit-banner"));
            foreach (var label in new[] { "Finish run", "Accept", "Compare", "Request more observations", "Reject…" })
            {
                var button = FindButton(page, label);
                Assert.False(button.HasAttribute("disabled"));
                Assert.False(button.HasAttribute("aria-describedby"));
            }
            Assert.True(reads >= 2);
        });

        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = coordinator.GetSnapshot(agent.RunId.ToString())!;
        Assert.Equal("This action is unavailable.", (await coordinator.AcceptAsync(snapshot, snapshot.Proposals[0])).Message);
    }

    [Fact]
    public async Task Render_FirstActionReadCompletesAfterDeadline_ShowsLimitAndDisablesActions()
    {
        using var run = new FirstActionRun(Services);
        Services.AddSingleton<IAgentProposalService>(new FakeAgentServices(AgentMode.Tune));
        var startTime = run.Clock.GetUtcNow().AddMinutes(1);
        using var fixture = new AgentRunReaderFixture(
            AgentRunReaderFixture.Deck(100, AgentRunReaderFixture.Card(AgentRunReaderFixture.First)), AgentMode.Tune,
            goals: [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }],
            startTime: startTime, root: run.Root);
        var proposal = fixture.Preview(adds: [AgentRunReaderFixture.Card(AgentRunReaderFixture.Second)],
            removes: [AgentRunReaderFixture.Card(AgentRunReaderFixture.First)]);
        fixture.Evaluate(proposal, 40, 60, observedAt: startTime);
        var state = fixture.State;
        run.QueueStatus(used: 0, state: state);
        StubFocusInterop();
        var page = Render<AgentWorkbench>();
        page.WaitForElement(".run-library", WorkbenchLoadTimeout);
        var deadline = state.RunSpec.Authorization.Budget.Deadline;
        run.Clock.Advance(deadline - run.Clock.GetUtcNow() - TimeSpan.FromTicks(1));
        using var proposalRead = new HeldStateRead();
        using var held = new HeldStateRead();
        var initialStateReads = run.StateReads;
        run.BeforeStateRead = reads =>
        {
            // Status, history and revision detail precede the proposal and card-name reads.
            if (reads == initialStateReads + 4)
            {
                proposalRead.Hold();
            }
            else if (reads == initialStateReads + 6)
            {
                held.Hold();
            }
        };
        var initialRenderCount = 0;
        var deadlineRenderCount = 0;

        try
        {
            await page.InvokeAsync(() =>
            {
                Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={fixture.RunId}");
                Assert.Empty(page.FindAll(".run-limit-banner"));
                initialRenderCount = page.RenderCount;
            });

            await proposalRead.Started;
            proposalRead.Dispose();
            await held.Started;
            page.WaitForAssertion(() => Assert.False(FindButton(page, "Accept").HasAttribute("disabled")), WorkbenchLoadTimeout);
            await page.InvokeAsync(() =>
            {
                // The asynchronous load publishes the run once while the first-action read is still pending.
                Assert.Equal(initialRenderCount + 1, page.RenderCount);
                Assert.Empty(page.FindAll(".run-limit-banner"));
                run.Clock.Advance(TimeSpan.FromTicks(1));
                Assert.Equal("Deadline passed", page.Find(".run-limit-banner h2").TextContent);
                deadlineRenderCount = page.RenderCount;
            });
        }
        finally
        {
            proposalRead.Dispose();
            held.Dispose();
        }

        page.WaitForAssertion(() =>
        {
            // Wait for the parameter load to finish after the held first-action read is released.
            Assert.True(page.RenderCount > deadlineRenderCount);
            Assert.Equal("Deadline passed", page.Find(".run-limit-banner h2").TextContent);
            foreach (var label in new[] { "Accept", "Compare", "Request more observations" })
            {
                AssertLimitHint(page, label, "The deadline passed at 00:10.");
            }
        });
        Assert.Null(GetPageField("_firstActionStatus").GetValue(page.Instance));
    }

    [Fact]
    public async Task DeadlineTimer_SameRunGetsLaterSnapshot_ReplacesArmedDeadline()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var oldDeadline = clock.GetUtcNow().AddMinutes(10);
        var newDeadline = oldDeadline.AddMinutes(10);
        agent.Deadline = oldDeadline;
        StubFocusInterop();
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);
        Assert.True(clock.IsTimerArmedAt(oldDeadline));

        agent.Deadline = newDeadline;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        Assert.NotNull(await coordinator.LoadAsync(runId));

        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Older"));
        ClickAndWait(FindButton(page, "Compare versions"));

        Assert.False(clock.IsTimerArmedAt(oldDeadline));
        Assert.True(clock.IsTimerArmedAt(newDeadline));
    }

    [Fact]
    public async Task ProposalActions_OnlyObservationsSpent_ShowsObserveReasonAndEnablesCompare()
    {
        UseDeadlineClock();
        var agent = Connect(AgentMode.Analyze);
        var available = new AgentBudgetCounterSnapshot { Limit = 3, Remaining = 3 };
        agent.ReportedBudget = new()
        {
            Observations = new() { Limit = 1, Used = 1, Exhausted = true },
            Proposals = available,
            AcceptedRevisions = available
        };
        await SeedEligibleProposalAsync(agent);
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindProposalsButton(page));

        AssertLimitHint(page, "Request more observations", "No observations left in this run.");
        var compare = FindButton(page, "Compare");
        Assert.False(compare.HasAttribute("disabled"));
        Assert.False(compare.HasAttribute("aria-describedby"));
    }

    [Fact]
    public async Task ProposalActions_DeadlineAndStalePreviewBlockAccept_ShowsDeadlineReason()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        var delay = TimeSpan.FromMinutes(10);
        agent.Deadline = clock.GetUtcNow() + delay;
        await SeedEligibleProposalAsync(agent, stale: true);
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());
        ClickAndWait(FindProposalsButton(page));
        AssertLimitHint(page, "Accept", StaleProposalReason(page,
            Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(agent.RunId.ToString())!));

        await page.InvokeAsync(() => clock.Advance(delay));

        AssertLimitHint(page, "Accept", "The deadline passed at 00:10.");
    }

    [Fact]
    public async Task History_ClockCrossesDeadlineOnSecondRead_ActionsAndBannerUseFirstReading()
    {
        // Exclude the header clock so a second read tests repeated limit evaluation.
        ComponentFactories.AddStub<RunHeader>();
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.CurrentRevisionParentId = agent.OlderRevisionId;
        var now = clock.GetUtcNow();
        agent.Deadline = now.AddHours(1).AddSeconds(1);
        StubFocusInterop();
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);
        ClickAndWait(FindButton(page, "History"));
        ClickAndWait(FindButton(page, "Older"));
        Assert.False(FindButton(page, "Rollback").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Compare versions").HasAttribute("disabled"));

        // The visible snapshot retains its original timer while the coordinator has a nearer deadline.
        agent.Deadline = now.AddTicks(1);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        Assert.NotNull(await coordinator.LoadAsync(runId));
        var reads = 0;
        clock.OnReadUtcNow = () =>
        {
            if (++reads == 2)
            {
                clock.Advance(TimeSpan.FromTicks(1));
            }
        };

        page.Render();

        Assert.Empty(page.FindAll(".run-limit-banner"));
        Assert.False(FindButton(page, "Rollback").HasAttribute("disabled"));
        Assert.False(FindButton(page, "Compare versions").HasAttribute("disabled"));

        Assert.Null(FindButton(page, "Rollback").GetAttribute("aria-describedby"));
        Assert.Null(FindButton(page, "Compare versions").GetAttribute("aria-describedby"));
        Assert.Equal(1, reads);

        clock.OnReadUtcNow = null;
        clock.Advance(TimeSpan.FromTicks(1));
        page.Render();

        Assert.Equal("Deadline passed", page.Find(".run-limit-banner h2").TextContent);
        AssertLimitHint(page, "Rollback", "The deadline passed at 00:00.");
        AssertLimitHint(page, "Compare versions", "The deadline passed at 00:00.");
    }

    [Fact]
    public void RunLimitBanner_LimitedRun_PrecedesHealthSummary()
    {
        UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.ReportedState = AgentWorkbenchRunState.DeadlineExpired;
        var page = OpenRun(agent.RunId.ToString());

        Assert.Collection(page.FindAll(".run-limit-banner, .run-health"),
            banner => Assert.Contains("run-limit-banner", banner.ClassList),
            health => Assert.Contains("run-health", health.ClassList));
    }

    /// <summary>Checks that opening the wizard disarms the deadline timer and reopening the run re-arms it.</summary>
    [Fact]
    public async Task DeadlineTimer_WizardOpensAndCloses_DisarmsAndRearmsDeadline()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        // Offset from a whole minute to distinguish the workbench timer from the header refresh.
        var deadline = clock.GetUtcNow().AddMinutes(20).AddSeconds(17);
        agent.Deadline = deadline;
        agent.ReportedState = AgentWorkbenchRunState.BudgetExhausted;
        var spent = new AgentBudgetCounterSnapshot
        {
            Limit = 1,
            Used = 1,
            Exhausted = true
        };
        agent.ReportedBudget = new()
        {
            Observations = new(),
            Proposals = spent,
            AcceptedRevisions = spent
        };
        StubFocusInterop();
        var runId = agent.RunId.ToString();
        var page = OpenRun(runId);
        Assert.True(clock.IsTimerArmedAt(deadline));

        FindButton(page, "Start a new run").Click();

        page.WaitForAssertion(() => Assert.Contains("Step 1 of 4", page.Markup));
        Assert.False(clock.IsTimerArmedAt(deadline));

        ClickAndWait(FindButton(page, "Cancel"));
        page.WaitForAssertion(() => Assert.Equal("Run library", page.Find("#run-library-heading").TextContent));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={runId}");

        try
        {
            await clock.WaitForTimerAsync(deadline - clock.GetUtcNow(), count: 2)
                .WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException("The deadline timer was not re-armed within five seconds of closing the wizard.", exception);
        }
        Assert.True(clock.IsTimerArmedAt(deadline));
        Assert.Empty(page.FindAll(".wizard-navigation"));
        Assert.Equal("Budget exhausted", page.Find(".run-limit-banner h2").TextContent);
    }

    /// <summary>Checks that switching runs replaces the armed deadline timer.</summary>
    [Fact]
    public async Task DeadlineTimer_SwitchingRuns_OnlyNewDeadlineRenders()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        // Why: Both delays exceed one minute, so the header's initial refresh cannot share either due time.
        var oldDelay = TimeSpan.FromMinutes(10);
        var newDelay = TimeSpan.FromMinutes(20);
        var oldDeadline = clock.GetUtcNow() + oldDelay;
        var newDeadline = clock.GetUtcNow() + newDelay;
        agent.Deadline = oldDeadline;
        var page = OpenRun(agent.RunId.ToString());
        Assert.True(clock.IsTimerArmedAt(oldDeadline));
        Assert.Empty(page.FindAll(".run-limit-banner"));

        agent.RunId = Guid.NewGuid();
        agent.Deadline = newDeadline;
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={agent.RunId}");
        page.WaitForAssertion(() => Assert.True(clock.IsTimerArmedAt(newDeadline)));
        Assert.False(clock.IsTimerArmedAt(oldDeadline));

        await page.InvokeAsync(() => clock.Advance(oldDelay));
        Assert.Empty(page.FindAll(".run-limit-banner"));

        await page.InvokeAsync(() => clock.Advance(newDelay - oldDelay));
        Assert.Equal("Deadline passed", page.Find(".run-limit-banner h2").TextContent);
    }

    [Fact]
    public void RunLimitBanner_InitializePending_DisablesStartAndExplainsWhy()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.Deadline = clock.GetUtcNow().AddMinutes(-1);
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        session.Draft = (new AgentRunDraftState { InitializePhase = AgentRunInitializePhase.Initializing }, 4);
        var page = OpenRun(agent.RunId.ToString());

        page.WaitForAssertion(() =>
        {
            Assert.Contains(page.FindAll("fieldset[disabled] .run-limit-banner button"),
                button => button.TextContent == "Start a new run");
            Assert.Contains("A run is being created. Wait for it to finish.", page.Markup);
        });
    }

    /// <summary>Checks that starting from the banner resumes the existing wizard step.</summary>
    [Fact]
    public void RunLimitBanner_ExistingDraft_ResumesItsStep()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.Deadline = clock.GetUtcNow().AddMinutes(-1);
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = new AgentRunDraftState();
        session.Draft = (draft, 2);
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());

        ClickAndWait(FindButton(page, "Start a new run"));
        var library = Render<AgentWorkbench>();

        Assert.Contains("Step 2 of 4", library.Markup);
        Assert.Same(draft, session.Draft?.Fields);
        Assert.Empty(library.FindAll(".run-limit-banner"));
        Assert.DoesNotContain("The deadline passed at", library.Markup);
    }

    private static string StaleProposalReason(IRenderedComponent<AgentWorkbench> page,
        DeckFlow.Studio.Models.Agent.AgentWorkbenchSnapshot snapshot)
    {
        var proposal = Assert.Single(page.FindComponents<ProposalCard>()).Instance.Proposal;
        return $"This proposal was made against {proposal.BaseRevisionLabel}. The run is now at {snapshot.Run.CurrentRevisionLabel}.";
    }

    private static string AssertLimitHint(IRenderedComponent<AgentWorkbench> page, string label, string text)
    {
        var hint = DescribeButton(page, label);
        Assert.Equal(text, hint.TextContent.Trim());
        Assert.False(hint.HasAttribute("hidden"));
        Assert.DoesNotContain("visually-hidden", hint.ClassList);
        return Assert.IsType<string>(hint.Id);
    }

    private static AngleSharp.Dom.IElement DescribeButton(IRenderedComponent<AgentWorkbench> page, string label)
    {
        var button = FindButton(page, label);
        Assert.True(button.HasAttribute("disabled"));
        var description = button.GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrWhiteSpace(description));
        return page.Find($"#{description}");
    }

    private async Task SeedEligibleProposalAsync(FakeAgentServices agent, bool stale = false)
    {
        agent.PreviewCandidateId = stale ? Guid.NewGuid() : agent.HistoricalRevisionId;
        agent.PreviewEvaluation = new() { Decision = AgentEvaluationDecision.Accepted, Reason = "Meets goals" };
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        await coordinator.LoadAsync(agent.RunId.ToString());
        await coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = stale ? agent.HistoricalRevisionId : agent.CurrentRevisionId }
        });
    }

    private ManualAgentTimeProvider UseDeadlineClock()
    {
        var clock = new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc };
        Services.AddSingleton<TimeProvider>(clock);
        return clock;
    }

    private static readonly TimeSpan WorkbenchLoadTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Checks that the run-limit action returns to an open wizard from a selected run.</summary>
    [Fact]
    public void RunLimitBanner_AlreadyOpenWizard_NavigatesBackToItsStep()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.Deadline = clock.GetUtcNow().AddMinutes(-1);
        var session = Services.GetRequiredService<AgentWorkbenchSessionState>();
        var draft = new AgentRunDraftState();
        session.Draft = (draft, 2);
        session.SetupVisible = true;
        StubFocusInterop();
        var page = OpenRun(agent.RunId.ToString());

        ClickAndWait(FindButton(page, "Start a new run"));

        Assert.EndsWith("/agent-workbench", Services.GetRequiredService<NavigationManager>().Uri);
        Assert.Contains("Step 2 of 4", Render<AgentWorkbench>().Markup);
        Assert.Same(draft, session.Draft?.Fields);
    }

    private IRenderedComponent<AgentWorkbench> OpenRun(string runId)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={runId}");
        var page = Render<AgentWorkbench>();
        WaitForWorkbenchLoad(page);
        return page;
    }

    internal static void WaitForWorkbenchLoad(IRenderedComponent<AgentWorkbench> page)
    {
        page.WaitForAssertion(() =>
        {
            Assert.DoesNotContain("Loading workbench…", page.Markup);
            if (page.FindAll(".run-launch-block").Count > 0)
            {
                Assert.NotEmpty(WaitingLine(page).TextContent);
            }
        }, WorkbenchLoadTimeout);
        page.InvokeAsync(() => { }).WaitAsync(WorkbenchLoadTimeout).GetAwaiter().GetResult();
    }

    [Fact]
    public void FinishedRunDefaultsToExport()
    {
        StubFocusInterop();
        var agent = Connect(AgentMode.Tune);
        agent.HasFinalRevision = true;
        var page = OpenRun(agent.RunId.ToString());

        Assert.Equal("Export", page.Find("#workbench-stage h2").TextContent);
        Assert.Equal("true", FindButton(page, "Export").GetAttribute("aria-pressed"));
        Assert.Equal("Download decklist", Assert.Single(page.FindAll(".stage-actions .btn-primary")).TextContent.Trim());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProposalReview_TwoStoredProposals_DecidesTheOpenOne(bool reject)
    {
        var clock = UseDeadlineClock();
        using var run = CreateDecisionRun(clock);
        StoreDecisionProposal(run, AgentRunReaderFixture.Second, clock);
        var second = StoreDecisionProposal(run, AgentRunReaderFixture.Third, clock);
        var agent = ConnectDecisionRun(run);
        using var page = OpenRun(run.RunId);
        var snapshot = DecisionSnapshot(agent);
        Assert.Equal(2, snapshot.Proposals.Count);
        Assert.Equal(2, snapshot.Proposals.Select(proposal => proposal.PreviewId).Distinct().Count());
        Assert.All(snapshot.Proposals, proposal => Assert.NotNull(proposal.BlobHash));
        Assert.Equal(2, snapshot.Proposals.Select(proposal => proposal.BlobHash).Distinct().Count());

        await page.InvokeAsync(() => FindProposalsButton(page).Click());
        Assert.Empty(page.FindAll("#workbench-stage article button"));
        Assert.Equal("Accept", Assert.Single(page.FindAll(".btn-primary")).TextContent.Trim());
        ClickAndWait(FindButton(page, "Compare"));
        Assert.Equal("Comparison", page.Find("#workbench-stage h2").TextContent);
        Assert.Equal("Back to proposal", Assert.Single(page.FindAll(".stage-actions .btn-primary")).TextContent.Trim());
        ClickAndWait(FindButton(page, "Back to proposal"));
        Assert.Equal("Proposal review", page.Find("#workbench-stage h2").TextContent);
        ClickAndWait(FindButton(page, "Chat"));
        Assert.Equal("Send", Assert.Single(page.FindAll(".stage-actions .btn-primary")).TextContent.Trim());

        await page.InvokeAsync(() => FindProposalsButton(page).Click());
        await page.InvokeAsync(() => page.Find($".proposal-entry[data-preview-id='{second.Id}']").Click());
        var selectedEntry = Assert.Single(page.FindAll(".proposal-entry[aria-pressed='true']"));
        Assert.Equal(second.Id, selectedEntry.GetAttribute("data-preview-id"));
        var opened = Assert.Single(snapshot.Proposals, proposal => proposal.PreviewId == second.Id);
        await ClickDecisionAsync(page, reject);
        AssertDecisionToken(snapshot, opened, DecisionRequest(agent, reject));
    }

    [Fact]
    public Task Accept_CoordinatorNewerThanRenderedSnapshot_ReachesServiceWithShownToken() =>
        AssertStaleDecisionAsync(reject: false, reevaluate: false);

    [Fact]
    public Task Reject_CoordinatorNewerThanRenderedSnapshot_ReachesServiceWithShownToken() =>
        AssertStaleDecisionAsync(reject: true, reevaluate: false);

    [Fact]
    public Task Accept_ProposalEvaluatedAgainAfterRender_SendsShownHash() =>
        AssertStaleDecisionAsync(reject: false, reevaluate: true);

    private async Task AssertStaleDecisionAsync(bool reject, bool reevaluate)
    {
        var clock = UseDeadlineClock();
        using var run = CreateDecisionRun(clock);
        var preview = StoreDecisionProposal(run, AgentRunReaderFixture.Second, clock);
        var agent = ConnectDecisionRun(run);
        const string message = "The service recognized the shown view.";
        agent.ApplyOverride = (_, _, context, _) => Task.FromResult(AgentWorkbenchResult.Rejected(context.OperationId, message, null));
        agent.RejectOverride = (_, context, _) => Task.FromResult(AgentWorkbenchResult.Rejected(context.OperationId, message, null));
        using var page = OpenRun(run.RunId);
        await page.InvokeAsync(() => FindProposalsButton(page).Click());
        var shown = DecisionSnapshot(agent);
        var proposal = Assert.Single(shown.Proposals);
        Assert.NotNull(proposal.BlobHash);

        if (reevaluate)
        {
            run.Evaluate(preview, 40, 70, observedAt: clock.GetUtcNow());
        }
        else
        {
            agent.CurrentRevisionId = Guid.NewGuid();
        }

        var latest = Assert.IsType<AgentWorkbenchSnapshot>(
            await DecisionCoordinator.RefreshAfterFirstActionAsync(run.RunId, CancellationToken.None));
        if (reevaluate)
        {
            var replacement = Assert.Single(latest.Proposals);
            Assert.Equal(proposal.PreviewId, replacement.PreviewId);
            Assert.NotEqual(proposal.BlobHash, replacement.BlobHash);
            Assert.Equal(shown.CurrentRevisionId, latest.CurrentRevisionId);
        }
        else
        {
            Assert.NotEqual(shown.CurrentRevisionId, latest.CurrentRevisionId);
        }

        await ClickDecisionAsync(page, reject);
        AssertDecisionToken(shown, proposal, DecisionRequest(agent, reject));
        Assert.Contains(message, page.Markup);
    }

    [Fact]
    public async Task Accept_ClickedTwice_CallsServiceOnce()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        var release = new TaskCompletionSource<AgentWorkbenchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ApplyOverride = (_, _, _, _) => release.Task;
        var first = DecisionCoordinator.AcceptAsync(snapshot, proposal);
        var result = AgentWorkbenchResult.Succeeded(Guid.NewGuid(), "Accepted");
        try
        {
            var second = DecisionCoordinator.AcceptAsync(snapshot, proposal);
            Assert.Same(first, second);
            release.SetResult(result);
            Assert.Same(result, await second);
            Assert.Single(agent.ApplyRequests);
        }
        finally
        {
            release.TrySetResult(result);
            await first;
        }
    }

    [Fact]
    public async Task Decision_WhileAnotherIsPending_DisablesBothControls()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent);
        StubFocusInterop();
        using var page = OpenRun(agent.RunId.ToString());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<AgentWorkbenchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ApplyOverride = (_, _, _, _) =>
        {
            started.SetResult();
            return release.Task;
        };
        var click = page.InvokeAsync(() => FindButton(page, "Accept").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        try
        {
            Assert.Same(started.Task, await Task.WhenAny(started.Task, click));
            await page.InvokeAsync(() =>
            {
                AssertHint(page, "Accept");
                AssertHint(page, "Reject…");
                Assert.Contains("Another decision for this run is still running.", page.Find(".stage-actions").TextContent);
            });
        }
        finally
        {
            release.SetResult(AgentWorkbenchResult.Rejected(Guid.NewGuid(), "Try again.", null));
            await click;
        }
    }

    [Theory]
    [InlineData("other verb")]
    [InlineData("other proposal")]
    [InlineData("other reason")]
    public async Task Decision_StaleCallbackWhileAnotherIsPending_MakesNoServiceCall(string scenario)
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent).WaitAsync(DecisionTimeout);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        var alternative = proposal with { PreviewId = new string('b', 64), BlobHash = new string('c', 64) };
        var release = new TaskCompletionSource<AgentWorkbenchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ApplyOverride = (_, _, _, _) => release.Task;
        agent.RejectOverride = (_, _, _) => release.Task;
        var first = scenario == "other reason"
            ? DecisionCoordinator.RejectAsync(snapshot, proposal, DecisionReason)
            : DecisionCoordinator.AcceptAsync(snapshot, proposal);
        Task<AgentWorkbenchResult> CompetingDecision() => scenario switch
        {
            "other verb" => DecisionCoordinator.RejectAsync(snapshot, proposal, DecisionReason),
            "other proposal" => DecisionCoordinator.AcceptAsync(snapshot, alternative),
            _ => DecisionCoordinator.RejectAsync(snapshot, proposal, "A different reason.")
        };

        try
        {
            var second = CompetingDecision();
            Assert.True(second.IsCompletedSuccessfully);
            var result = await second.WaitAsync(DecisionTimeout);
            Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
            Assert.Null(result.ErrorCode);
            Assert.Equal("Another decision for this run is still running.", result.Message);
            Assert.Equal(1, agent.ApplyRequests.Count + agent.RejectRequests.Count);
        }
        finally
        {
            release.SetResult(AgentWorkbenchResult.Rejected(Guid.NewGuid(), "Try again.", null));
            await first.WaitAsync(DecisionTimeout);
        }

        await CompetingDecision().WaitAsync(DecisionTimeout);
        Assert.Equal(2, agent.ApplyRequests.Count + agent.RejectRequests.Count);
    }

    [Fact]
    public async Task Accept_CancelledAfterServiceAnswered_ReturnsServiceResult()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent).WaitAsync(DecisionTimeout);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        using var cancellation = new CancellationTokenSource();
        const string message = "The proposal was accepted and stored.";
        agent.ApplyOverride = (_, _, context, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, message));
        };

        var result = await DecisionCoordinator.AcceptAsync(snapshot, proposal, cancellation.Token).WaitAsync(DecisionTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(message, result.Message);
        var activity = DecisionSnapshot(agent).Activity.Last();
        Assert.Equal(message, activity.Outcome);
        Assert.Equal("Completed", activity.State);
    }

    [Fact]
    public async Task Reject_CancelledAfterServiceAnswered_ReturnsServiceResult()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent).WaitAsync(DecisionTimeout);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        using var cancellation = new CancellationTokenSource();
        const string message = "The proposal was rejected and stored.";
        agent.RejectOverride = (_, context, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, message));
        };

        var result = await DecisionCoordinator.RejectAsync(snapshot, proposal, DecisionReason, cancellation.Token).WaitAsync(DecisionTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(message, result.Message);
        var activity = DecisionSnapshot(agent).Activity.Last();
        Assert.Equal(message, activity.Outcome);
        Assert.Equal("Completed", activity.State);
    }

    [Fact]
    public async Task Accept_ReloadThrowsAfterServiceAnswered_ReturnsServiceResult()
    {
        var clock = UseDeadlineClock();
        using var run = CreateDecisionRun(clock);
        StoreDecisionProposal(run, AgentRunReaderFixture.Second, clock);
        var agent = ConnectDecisionRun(run);
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(builder => builder.AddProvider(logs));
        var readerClock = new ManualAgentTimeProvider();
        Services.AddSingleton(provider => new AgentRunStoreReader(run.Root,
            provider.GetRequiredService<IAgentRunRootProbe>(), readerClock, retryCount: 0));
        await DecisionCoordinator.LoadAsync(run.RunId).WaitAsync(DecisionTimeout);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        const string message = "The proposal was stored before the reload failed.";
        var exception = new InvalidOperationException("Proposal reload failed.");
        agent.ApplyOverride = (_, _, context, _) =>
        {
            readerClock.OnReadUtcNow = () => throw exception;
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, message));
        };

        var result = await DecisionCoordinator.AcceptAsync(snapshot, proposal).WaitAsync(DecisionTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(message, result.Message);
        var activity = DecisionSnapshot(agent).Activity.Last();
        Assert.Equal(message, activity.Outcome);
        Assert.Equal("Completed", activity.State);
        var warning = Assert.Single(logs.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Same(exception, warning.Exception);
        Assert.DoesNotContain("Proposal reload failed.", warning.Message);
    }

    /// <summary>Checks that a cancelled reload keeps the service result and logs only the exception type.</summary>
    [Fact]
    public async Task Accept_ReloadCancelledAfterServiceAnswered_LogsWithoutExceptionObject()
    {
        var clock = UseDeadlineClock();
        using var run = CreateDecisionRun(clock);
        StoreDecisionProposal(run, AgentRunReaderFixture.Second, clock);
        var agent = ConnectDecisionRun(run);
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(builder => builder.AddProvider(logs));
        var readerClock = new ManualAgentTimeProvider();
        Services.AddSingleton(provider => new AgentRunStoreReader(run.Root,
            provider.GetRequiredService<IAgentRunRootProbe>(), readerClock, retryCount: 0));
        await DecisionCoordinator.LoadAsync(run.RunId).WaitAsync(DecisionTimeout);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        const string message = "The proposal was stored before the reload was cancelled.";
        agent.ApplyOverride = (_, _, context, _) =>
        {
            readerClock.OnReadUtcNow = () => throw new OperationCanceledException();
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, message));
        };

        var result = await DecisionCoordinator.AcceptAsync(snapshot, proposal).WaitAsync(DecisionTimeout);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(message, result.Message);
        var warning = Assert.Single(logs.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Null(warning.Exception);
        Assert.Contains(nameof(OperationCanceledException), warning.Message);
    }

    [Fact]
    public async Task Decision_ServiceThrows_PageShowsFixedSentenceAndStaysUsable()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent).WaitAsync(DecisionTimeout);
        StubFocusInterop();
        using var page = OpenRun(agent.RunId.ToString());
        var exception = new InvalidOperationException("Apply service failed after start.");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<AgentWorkbenchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ApplyOverride = (_, _, _, _) =>
        {
            started.TrySetResult();
            return answer.Task;
        };

        var click = ClickDecisionAsync(page, reject: false);
        try
        {
            await started.Task.WaitAsync(DecisionTimeout);
        }
        finally
        {
            answer.SetException(exception);
        }

        await click.WaitAsync(DecisionTimeout);

        const string message = "Studio could not confirm the result. Load the run again to see whether the decision was stored.";
        Assert.Contains(page.FindAll("[role='status']"), element => element.TextContent.Trim() == message);
        Assert.DoesNotContain(exception.Message, page.Markup);
        Assert.DoesNotContain("Another decision for this run is still running.", page.Find(".stage-actions").TextContent);
        Assert.Single(agent.ApplyRequests);

        await ClickDecisionAsync(page, reject: false).WaitAsync(DecisionTimeout);

        Assert.Equal(2, agent.ApplyRequests.Count);
    }

    /// <summary>Checks that a failed decision warning includes the run and exception type without exposing exception details.</summary>
    [Fact]
    public async Task Decision_ServiceThrows_PageLogsRunAndExceptionType()
    {
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(builder => builder.AddProvider(logs));
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent).WaitAsync(DecisionTimeout);
        StubFocusInterop();
        var runId = agent.RunId.ToString();
        using var page = OpenRun(runId);
        const string marker = "Private decision service failure details.";
        agent.ApplyOverride = (_, _, _, _) => Task.FromException<AgentWorkbenchResult>(new InvalidOperationException(marker));

        await ClickDecisionAsync(page, reject: false).WaitAsync(DecisionTimeout);

        var warning = Assert.Single(logs.Logger.Entries, entry => entry.Level == LogLevel.Warning
            && entry.Message.StartsWith("Proposal decision failed", StringComparison.Ordinal));
        Assert.Contains(runId, warning.Message);
        Assert.Contains(nameof(InvalidOperationException), warning.Message);
        Assert.Null(warning.Exception);
        Assert.DoesNotContain(marker, warning.Message);
    }

    [Fact]
    public async Task Decision_ServiceThrows_ReleasesTheRunsDecisionSlot()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent).WaitAsync(DecisionTimeout);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        var exception = new InvalidOperationException("Apply failed before answering.");
        agent.ApplyOverride = (_, _, _, _) => throw exception;

        var first = DecisionCoordinator.AcceptAsync(snapshot, proposal);
        Assert.Same(exception, await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(DecisionTimeout)));
        Assert.Single(agent.ApplyRequests);
        var rejectCalls = agent.RejectRequests.Count;

        var second = await DecisionCoordinator.RejectAsync(snapshot, proposal, DecisionReason).WaitAsync(DecisionTimeout);

        Assert.Equal(rejectCalls + 1, agent.RejectRequests.Count);
        Assert.NotEqual("Another decision for this run is still running.", second.Message);
    }

    [Fact]
    public async Task Decision_CancelledBeforeServiceAnswers_ReleasesTheRunsDecisionSlot()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent).WaitAsync(DecisionTimeout);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        using var cancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<AgentWorkbenchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ApplyOverride = (_, _, _, token) =>
        {
            var pending = answer.Task.WaitAsync(token);
            started.SetResult();
            return pending;
        };

        var first = DecisionCoordinator.AcceptAsync(snapshot, proposal, cancellation.Token);
        try
        {
            await started.Task.WaitAsync(DecisionTimeout);
        }
        finally
        {
            cancellation.Cancel();
        }

        var cancelled = await first.WaitAsync(DecisionTimeout);
        Assert.Equal(AgentWorkbenchOutcome.Cancelled, cancelled.Outcome);
        Assert.Equal("The operation was cancelled.", cancelled.Message);
        var rejectCalls = agent.RejectRequests.Count;

        var second = await DecisionCoordinator.RejectAsync(snapshot, proposal, DecisionReason).WaitAsync(DecisionTimeout);

        Assert.Equal(rejectCalls + 1, agent.RejectRequests.Count);
        Assert.NotEqual("Another decision for this run is still running.", second.Message);
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, false)]
    [InlineData(false, "invalid", false)]
    [InlineData(true, "invalid", false)]
    [InlineData(false, "00000000-0000-0000-0000-000000000000", false)]
    [InlineData(true, "00000000-0000-0000-0000-000000000000", false)]
    [InlineData(false, null, true)]
    [InlineData(true, null, true)]
    public async Task Decision_ShownIdentityInvalid_MakesNoServiceCall(bool reject, string? revision, bool invalidPreview)
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent);
        StubFocusInterop();
        using var page = OpenRun(agent.RunId.ToString());
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        if (invalidPreview)
        {
            proposal = proposal with { PreviewId = "invalid" };
        }

        var shown = snapshot with { CurrentRevisionId = invalidPreview ? snapshot.CurrentRevisionId : revision, Proposals = [proposal] };
        await page.InvokeAsync(() =>
        {
            typeof(AgentWorkbench).GetField("_snapshot", PageMembers)!.SetValue(page.Instance, shown);
            page.Render();
            AssertHint(page, "Accept");
            AssertHint(page, "Reject…");
            Assert.Contains("Studio cannot identify this proposal. Load the run again.", page.Find(".stage-actions").TextContent);
        });

        var result = await (reject ? DecisionCoordinator.RejectAsync(shown, proposal, DecisionReason)
            : DecisionCoordinator.AcceptAsync(shown, proposal));
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Studio cannot identify this proposal. Load the run again.", result.Message);
        Assert.Empty(agent.ApplyRequests);
        Assert.Empty(agent.RejectRequests);
    }

    [Fact]
    public async Task Decision_AfterDeadline_BlocksAcceptOnly()
    {
        var clock = UseDeadlineClock();
        var agent = Connect(AgentMode.Tune);
        agent.Deadline = clock.GetUtcNow().AddMinutes(1);
        await SeedEligibleProposalAsync(agent);
        StubFocusInterop();
        using var page = OpenRun(agent.RunId.ToString());
        var shown = DecisionSnapshot(agent);
        var proposal = Assert.Single(shown.Proposals);
        Assert.False(FindButton(page, "Accept").HasAttribute("disabled"));
        await page.InvokeAsync(() => clock.Advance(TimeSpan.FromMinutes(2)));

        var accept = await DecisionCoordinator.AcceptAsync(shown, proposal);
        Assert.Equal("This action is unavailable.", accept.Message);
        Assert.Equal(AgentWorkbenchOutcome.Rejected, accept.Outcome);
        Assert.Empty(agent.ApplyRequests);
        await DecisionCoordinator.RejectAsync(shown, proposal, DecisionReason);
        AssertDecisionToken(shown, proposal, DecisionRequest(agent, reject: true));
    }

    [Theory]
    [InlineData(0, ' ')]
    [InlineData(3, ' ')]
    [InlineData(2049, 'a')]
    public async Task Reject_InvalidReason_MakesNoServiceCall(int length, char character)
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent);
        var snapshot = DecisionSnapshot(agent);
        var reason = new string(character, length);
        var result = await DecisionCoordinator.RejectAsync(snapshot, Assert.Single(snapshot.Proposals), reason);
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Reject rationale must be between 1 and 2048 characters and contain non-whitespace text.", result.Message);
        Assert.Empty(agent.RejectRequests);
    }

    [Fact]
    public async Task Decision_OnlyAnAnswerOfTheServiceLoadsTheRun()
    {
        var agent = Connect(AgentMode.Tune);
        await SeedEligibleProposalAsync(agent);
        var snapshot = DecisionSnapshot(agent);
        var proposal = Assert.Single(snapshot.Proposals);
        var reads = agent.StatusRequests;
        var malformed = await DecisionCoordinator.RejectAsync(snapshot, proposal, "");
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, malformed.Outcome);
        Assert.Equal(reads, agent.StatusRequests);

        var release = new TaskCompletionSource<AgentWorkbenchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ApplyOverride = (_, _, _, _) => release.Task;
        var first = DecisionCoordinator.AcceptAsync(snapshot, proposal);
        var duplicate = DecisionCoordinator.AcceptAsync(snapshot, proposal);
        Assert.Same(first, duplicate);
        var refused = AgentWorkbenchResult.Rejected(Guid.NewGuid(), "Refused in the service.", null);
        release.SetResult(refused);
        Assert.Same(refused, await first);
        Assert.Same(refused, await duplicate);
        Assert.Equal(reads + 1, agent.StatusRequests);
        Assert.Single(agent.ApplyRequests);

        agent.RejectSucceeds = true;
        var stored = await DecisionCoordinator.RejectAsync(snapshot, proposal, DecisionReason);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, stored.Outcome);
        Assert.Equal(reads + 2, agent.StatusRequests);
        Assert.Single(agent.RejectRequests);
    }

    [Fact]
    public async Task Rollback_CoordinatorNewerThanRenderedSnapshot_StaysRefused()
    {
        var agent = Connect(AgentMode.Tune);
        agent.CurrentRevisionParentId = agent.HistoricalRevisionId;
        await SeedEligibleProposalAsync(agent);
        StubFocusInterop();
        using var page = OpenRun(agent.RunId.ToString());
        var shown = DecisionSnapshot(agent);
        var ancestor = agent.HistoricalRevisionId.ToString();
        Assert.True(DecisionCoordinator.IsEnabled(shown, AgentWorkbenchOperation.Rollback, ancestor));

        agent.CurrentRevisionId = Guid.NewGuid();
        var latest = Assert.IsType<AgentWorkbenchSnapshot>(
            await DecisionCoordinator.RefreshAfterFirstActionAsync(agent.RunId.ToString(), CancellationToken.None));
        Assert.NotEqual(shown.CurrentRevisionId, latest.CurrentRevisionId);
        Assert.True(DecisionCoordinator.IsEnabled(latest, AgentWorkbenchOperation.Rollback, ancestor));
        Assert.Equal("This action is unavailable.", await DecisionCoordinator.RollbackAsync(shown, ancestor));
    }

    private const string DecisionReason = "Keep the current deck.";
    private static readonly TimeSpan DecisionTimeout = TimeSpan.FromSeconds(30);

    private AgentWorkbenchCoordinator DecisionCoordinator => Services.GetRequiredService<AgentWorkbenchCoordinator>();

    private AgentWorkbenchSnapshot DecisionSnapshot(FakeAgentServices agent) =>
        Assert.IsType<AgentWorkbenchSnapshot>(DecisionCoordinator.GetSnapshot(agent.RunId.ToString()));

    private static AgentRunReaderFixture CreateDecisionRun(ManualAgentTimeProvider clock) =>
        new(AgentRunReaderFixture.Deck(100, AgentRunReaderFixture.Card(AgentRunReaderFixture.First)), AgentMode.Tune,
            goals: [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }],
            startTime: clock.GetUtcNow());

    private static AgentRevisionPreview StoreDecisionProposal(AgentRunReaderFixture run, Guid added, ManualAgentTimeProvider clock) =>
        run.Evaluate(run.Preview(adds: [AgentRunReaderFixture.Card(added)], removes: [AgentRunReaderFixture.Card(AgentRunReaderFixture.First)]),
            40, 60, observedAt: clock.GetUtcNow());

    private FakeAgentServices ConnectDecisionRun(AgentRunReaderFixture run)
    {
        var agent = new FakeAgentServices(AgentMode.Tune)
        {
            RunId = run.RunGuid,
            CurrentRevisionId = run.State.CurrentRevisionId,
            Deadline = run.State.RunSpec.Authorization.Budget.Deadline
        };
        Services.AddStoreBackedAgentWorkbench(run.Root);
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService>(agent);
        StubFocusInterop();
        return agent;
    }

    private static async Task ClickDecisionAsync(IRenderedComponent<AgentWorkbench> page, bool reject)
    {
        if (reject)
        {
            await page.InvokeAsync(() => FindButton(page, "Reject…")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
            await page.InvokeAsync(() => page.Find(".stage-actions input[required]").Input(DecisionReason));
        }

        await page.InvokeAsync(() => FindButton(page, reject ? "Reject" : "Accept")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
    }

    private static AgentProposalViewToken DecisionRequest(FakeAgentServices agent, bool reject)
    {
        if (!reject)
        {
            return Assert.Single(agent.ApplyRequests);
        }

        var request = Assert.Single(agent.RejectRequests);
        Assert.Equal(DecisionReason, request.Rationale);
        return request.View;
    }

    private static void AssertDecisionToken(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal, AgentProposalViewToken view)
    {
        Assert.Equal(proposal.PreviewId, view.PreviewId.Value);
        Assert.Equal(proposal.BlobHash, view.PreviewBlobHash);
        Assert.Equal(Guid.Parse(snapshot.CurrentRevisionId!), view.CurrentRevisionId);
    }

    [Fact]
    public void DockReplacesLegacyRegionsAndRunNameIsTheOnlyHeadingOne()
    {
        StubFocusInterop();
        var page = Render<AgentWorkbench>();
        Assert.Equal("Agent Workbench", Assert.Single(page.FindAll("h1")).TextContent);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-tune");

        page.WaitForAssertion(() => Assert.Equal("Sample Tune run", Assert.Single(page.FindAll("h1")).TextContent));
        Assert.Equal("button", FindButton(page, "Run library").GetAttribute("type"));
        var finish = page.Find("header .run-actions button.btn-outline-secondary");
        Assert.Equal("Finish run", finish.TextContent.Trim());
        Assert.True(finish.HasAttribute("disabled"));
        Assert.Empty(page.FindAll("#workbench-versions, #workbench-comparison-heading, .workbench-footer, .agent-tabs"));
        ClickAndWait(FindButton(page, "History"));
        Assert.NotNull(page.Find("#workbench-stage .revision-history-list"));
        ClickAndWait(FindButton(page, "Export"));
        Assert.NotNull(page.Find("#workbench-stage .workbench-export"));
        ClickAndWait(FindButton(page, "Close"));
        Assert.Equal("History", page.Find("#workbench-stage h2").TextContent);
    }

    // Why: bUnit's synchronous Click can return while the dispatcher still has the event queued.
    internal static void ClickAndWait(AngleSharp.Dom.IElement button) =>
        button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs())
            .WaitAsync(WorkbenchLoadTimeout).GetAwaiter().GetResult();

    private static AngleSharp.Dom.IElement FindProposalsButton(IRenderedComponent<AgentWorkbench> page) =>
        page.FindAll(".stage-dock button").Single(button => button.TextContent.Trim().StartsWith("Proposal (", StringComparison.Ordinal));

    private static AngleSharp.Dom.IElement FindButton(IRenderedComponent<AgentWorkbench> page, string label) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == label);
}

internal sealed class FakeAgentServices(AgentMode mode) : IAgentRunService, IAgentProposalService, IAgentObservationService
{
    internal int ReadRequests { get; private set; }
    internal int StatusRequests { get; private set; }
    internal bool StatusMissing { get; set; }
    internal bool HasFinalRevision { get; set; }
    internal Guid? SelectedRevisionOverride { get; set; }
    internal Guid? AdditionalRunId { get; set; }
    internal DateTimeOffset? Deadline { get; set; }
    internal AgentWorkbenchRunState? ReportedState { get; set; }
    internal AgentBudgetSnapshot? ReportedBudget { get; set; }
    internal bool CompareFails { get; set; }
    internal bool RejectSucceeds { get; set; }
    internal Guid? MissingRevisionId { get; set; }
    internal Task CompareRelease { get; set; } = Task.CompletedTask;
    internal Task PreviewRelease { get; set; } = Task.CompletedTask;
    internal AgentGoalEvaluation? RevisionGoal { get; set; }
    internal string? HistoricalLabel { get; set; } = "Historical";
    internal bool CategoryDataAvailable { get; set; }
    internal AgentCardDetailState DeckDetailState { get; set; }
    internal IReadOnlyList<AgentRunDeckEntry> RevisionDeck { get; set; } = [];
    internal Guid? PreviewCandidateId { get; set; }
    internal string? PreviewIdOverride { get; set; }
    internal AgentDeckValidationReason? RevisionValidationReason { get; set; }
    internal List<AgentProposalViewToken> ApplyRequests { get; } = [];
    internal List<AgentRejectRequest> RejectRequests { get; } = [];
    internal AgentEvaluationResult? PreviewEvaluation { get; set; }
    internal AgentRunStatusSummary? PreviewStatus { get; set; }
    internal AgentWorkbenchResult<AgentRunStatus>? StatusOverride { get; set; }
    internal Func<Guid, AgentProposalViewToken, AgentWorkbenchOperationContext, CancellationToken, Task<AgentWorkbenchResult>>? ApplyOverride { get; set; }
    internal Func<AgentRejectRequest, AgentWorkbenchOperationContext, CancellationToken, Task<AgentWorkbenchResult>>? RejectOverride { get; set; }

    public Guid RunId { get; internal set; } = Guid.NewGuid();
    public Guid CurrentRevisionId { get; set; } = Guid.NewGuid();
    public Guid HistoricalRevisionId { get; } = Guid.NewGuid();
    public Guid OlderRevisionId { get; } = Guid.NewGuid();
    public Guid? CurrentRevisionParentId { get; set; }

    public List<(Guid RunId, Guid RevisionId, Guid AgainstRevisionId)> RevisionComparisons { get; } = [];
    public List<Guid> AnalyzeComparisons { get; } = [];
    public List<AgentWorkbenchOperationContext> FinishCalls { get; } = [];
    public TaskCompletionSource FinishStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<AgentWorkbenchResult<AgentRunOutcome>> FinishCompletion { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        StatusRequests++;
        ReadRequests++;
        Assert.True(runId == RunId || runId == AdditionalRunId);
        if (StatusOverride is { } status)
        {
            return Task.FromResult(status);
        }

        if (StatusMissing)
        {
            return Task.FromResult(new AgentWorkbenchResult<AgentRunStatus>
            {
                Outcome = AgentWorkbenchOutcome.ExecutionFailure,
                Message = "Status missing"
            });
        }

        return Success(new AgentRunStatus
        {
            RunId = runId,
            Mode = mode,
            Pool = AgentPoolMode.OriginalOnly,
            KnowledgeSource = AgentProvider.ProductionCategories,
            DecklistRevisionId = CurrentRevisionId,
            Decklist = RevisionDeck,
            Goldfish = new() { IsValid = false },
            Status = new()
            {
                State = ReportedState ?? (HasFinalRevision ? AgentWorkbenchRunState.Finalized : AgentWorkbenchRunState.Active),
                CurrentRevisionId = CurrentRevisionId,
                SelectedRevisionId = HasFinalRevision ? SelectedRevisionOverride ?? CurrentRevisionId : null,
                UnmetRequirements = UnmetRequirements,
                Deadline = Deadline ?? DateTimeOffset.UtcNow.AddDays(1),
                Budget = ReportedBudget ?? new() { Observations = new(), Proposals = new(), AcceptedRevisions = new() }
            }
        });
    }

    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(Guid runId,
        CancellationToken cancellationToken = default) => Success<IReadOnlyList<AgentRunRevisionLineageEntry>>(
        [
            new() { RevisionId = CurrentRevisionId, ParentRevisionId = CurrentRevisionParentId, Label = "Current" },
            new() { RevisionId = HistoricalRevisionId, Label = HistoricalLabel },
            new() { RevisionId = OlderRevisionId, Label = "Older" }
        ]);

    public AgentEvaluationGateStatus? RevisionGateStatus { get; set; } = AgentEvaluationGateStatus.Diagnostic;
    public IReadOnlyList<AgentUnmetRequirement> UnmetRequirements { get; set; } = [];
    public AgentRunOutcome? StoredOutcome { get; set; }
    internal Func<Guid, CancellationToken, Task<AgentWorkbenchResult<AgentRunOutcome>>>? OutcomeReader { get; set; }
    public bool ThrowOnOutcomeRead { get; set; }
    public AgentEvaluationDecision RevisionDecision { get; set; } = AgentEvaluationDecision.Accepted;
    public int OutcomeRequests { get; private set; }

    public Task<AgentWorkbenchResult<AgentRunOutcome>> GetOutcomeAsync(Guid runId,
        CancellationToken cancellationToken = default)
    {
        OutcomeRequests++;
        if (ThrowOnOutcomeRead)
        {
            throw new InvalidOperationException("Internal outcome read failure.");
        }

        if (OutcomeReader is { } read)
        {
            return read(runId, cancellationToken);
        }

        return StoredOutcome is { } outcome ? Success(outcome)
            : Task.FromResult(AgentWorkbenchResult<AgentRunOutcome>.ExecutionFailure(Guid.NewGuid(), "Finish evidence could not be read."));
    }

    public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(Guid runId, Guid revisionId,
        CancellationToken cancellationToken = default)
    {
        ReadRequests++;
        if (revisionId == MissingRevisionId)
        {
            return Task.FromResult(new AgentWorkbenchResult<AgentRunRevisionDetail>
            {
                Outcome = AgentWorkbenchOutcome.ExecutionFailure,
                Message = "Revision missing"
            });
        }

        return Success(new AgentRunRevisionDetail
        {
            Lineage = new() { RevisionId = revisionId },
            CategoryDataAvailable = CategoryDataAvailable,
            CardDetailState = DeckDetailState,
            Decklist = RevisionDeck,
            Evaluation = new()
            {
                Decision = RevisionDecision,
                Reason = "Evaluation complete",
                Goals = RevisionGoal is { } goal ? [goal] : [],
                Gates = RevisionGateStatus is { } gate
                    ? [new() { Status = gate, Reason = "Inherited violation", ValidationReason = RevisionValidationReason }]
                    : []
            }
        });
    }

    public async Task<AgentWorkbenchResult<AgentObservationResult>> CompareRevisionsAsync(Guid runId, Guid revisionId,
        Guid againstRevisionId, AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
    {
        RevisionComparisons.Add((runId, revisionId, againstRevisionId));
        await CompareRelease;
        if (CompareFails)
        {
            return await FailedComparison<AgentObservationResult>();
        }

        Assert.Equal(AgentWorkbenchCaller.Owner, context.Caller);
        Assert.NotEqual(Guid.Empty, context.OperationId);
        return await Success(new AgentObservationResult
        {
            Tool = AgentObservationTool.Compare,
            Provider = AgentProvider.Scryfall,
            RevisionId = revisionId,
            MeasuredAt = DateTimeOffset.UtcNow,
            IsProvisional = true
        }, "Compared revisions");
    }

    public Task<AgentWorkbenchResult<AgentAnalyzeResult>> CompareAnalyzeAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        AnalyzeComparisons.Add(runId);
        if (CompareFails)
        {
            return FailedComparison<AgentAnalyzeResult>();
        }

        return Success(new AgentAnalyzeResult
        {
            Ranking =
            [
                new()
                {
                    Relation = AgentAnalyzeRankingRelation.Tied, Basis = AgentAnalyzeRankingBasis.Measured,
                    VersionIds = [CurrentRevisionId, HistoricalRevisionId], EvidenceIds = []
                }
            ],
            Diagnosis = [],
            FailingVersions = [],
            GoldfishContext = [],
            TradeOffs = [],
            Unknowns = [],
            Lineage = [],
            ExactList = new Dictionary<Guid, IReadOnlyList<AgentAnalyzeCard>>()
        });
    }

    public async Task<AgentWorkbenchResult<AgentProposalPreview>> PreviewAsync(AgentPreviewRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
    {
        await PreviewRelease;
        Assert.True(AgentPreviewId.TryParse(PreviewIdOverride ?? new string('a', 64), out var previewId));
        var stale = request.ChangeSet.BaseRevisionId != CurrentRevisionId;
        return AgentWorkbenchResult<AgentProposalPreview>.Succeeded(Guid.NewGuid(), new AgentProposalPreview
        {
            PreviewId = previewId,
            BaseRevisionId = request.ChangeSet.BaseRevisionId,
            CandidateRevisionId = PreviewCandidateId ?? Guid.NewGuid(),
            Rationale = stale ? "Stale preview" : "Unknown goal preview",
            Evaluation = PreviewEvaluation ?? new()
            {
                Decision = AgentEvaluationDecision.Accepted,
                Reason = "Goal is unknown",
                Goals = stale ? [] : [new() { GoalIndex = 0, Goal = new(), Status = AgentGoalEvaluationStatus.Unknown, Reason = "Unknown" }]
            }
        }, "Success", PreviewStatus);
    }

    public Task<AgentWorkbenchResult<AgentRunOutcome>> FinishAsync(Guid runId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
    {
        FinishCalls.Add(context);
        FinishStarted.TrySetResult();
        return FinishCompletion.Task;
    }

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentObservationResult>> ObserveAsync(AgentObserveRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Success(new AgentObservationResult
        {
            Tool = request.Tool,
            RevisionId = request.RevisionId,
            Provider = AgentProvider.Scryfall,
            MeasuredAt = DateTimeOffset.UtcNow
        }, "Observation outcome");

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentObservationResult>> DiscoverAsync(AgentDiscoverRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    private static Task<AgentWorkbenchResult<T>> FailedComparison<T>() =>
        Task.FromResult(new AgentWorkbenchResult<T>
        {
            Outcome = AgentWorkbenchOutcome.ExecutionFailure,
            Message = "Comparison failed"
        });

    private static Task<AgentWorkbenchResult<T>> Success<T>(T value, string message = "Success") =>
        Task.FromResult(AgentWorkbenchResult<T>.Succeeded(Guid.NewGuid(), value, message));

    internal Func<AgentDraftRunSpecRequest, Task<AgentWorkbenchResult<AgentRunSpecDraft>>>? DraftOverride { get; set; }

    internal bool DisconnectInitialize { get; set; }
    internal int DraftRequests { get; private set; }
    internal AgentInitializeRunRequest? LastInitializeRequest { get; private set; }

    public Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(AgentDraftRunSpecRequest request,
        CancellationToken cancellationToken = default)
    {
        DraftRequests++;
        if (DraftOverride is { } draft)
        {
            return draft(request);
        }

        var commanderId = Guid.Parse("b3694291-47f0-4644-8d9c-24587506ad3a");
        return Success(new AgentRunSpecDraft
        {
            Spec = new()
            {
                SchemaVersion = 1,
                RunId = RunId,
                Mode = mode,
                Commanders = [new() { CardId = commanderId, Slot = 1 }],
                InitialDeck = [new() { CardId = commanderId, Zone = AgentZone.CommandZone, Quantity = 1 }],
                KnowledgeSource = AgentProvider.Local,
                CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>
                {
                    [commanderId] = new() { Name = "Commander" }
                }
            }
        });
    }

    internal int InitializeRequests { get; private set; }
    internal int ListRequests { get; private set; }
    internal bool RunIsListed { get; set; } = true;
    internal Func<AgentWorkbenchOperationContext, CancellationToken, Task<AgentRunInitializationResult>>? InitializeOverride { get; set; }

    public Task<AgentRunInitializationResult> InitializeAsync(AgentInitializeRunRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
    {
        InitializeRequests++;
        LastInitializeRequest = request;
        return InitializeOverride is { } initialize
            ? initialize(context, cancellationToken)
            : DisconnectInitialize
                ? new NotConnectedAgentRunService().InitializeAsync(request, context, cancellationToken)
                : Task.FromResult(new AgentRunInitializationResult(AgentRunInitializationKind.Created, RunId,
                    AgentWorkbenchOutcome.Succeeded, "Initialized a run.", context.OperationId, false));
    }

    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(AgentRunListFilter filter,
        CancellationToken cancellationToken = default)
    {
        ListRequests++;
        if (!RunIsListed)
        {
            return Success<IReadOnlyList<AgentRunSummary>>([]);
        }

        return Success<IReadOnlyList<AgentRunSummary>>(
        [
            new() { RunId = RunId, DisplayName = "Connected run", Mode = mode, Pool = AgentPoolMode.OriginalOnly,
                State = AgentWorkbenchRunState.Active, CurrentRevisionId = CurrentRevisionId }
        ]);
    }

    public Task<AgentWorkbenchResult> ApplyAsync(Guid runId, AgentProposalViewToken view,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
    {
        ApplyRequests.Add(view);
        return ApplyOverride is { } apply
            ? apply(runId, view, context, cancellationToken)
            : Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Fake accept outcome"));
    }

    public Task<AgentWorkbenchResult> RejectAsync(AgentRejectRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
    {
        RejectRequests.Add(request);
        return RejectOverride is { } reject
            ? reject(request, context, cancellationToken)
            : Task.FromResult(RejectSucceeds
                ? AgentWorkbenchResult.Succeeded(context.OperationId, "Fake reject outcome")
                : AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Fake reject outcome"));
    }

    public Task<AgentWorkbenchResult<AgentEvaluationResult>> RollbackAsync(AgentRollbackRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<AgentWorkbenchResult<AgentDeckRevision>> ImportAsync(AgentImportRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
