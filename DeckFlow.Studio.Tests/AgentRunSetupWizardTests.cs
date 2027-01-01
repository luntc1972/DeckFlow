using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.Tests.Services.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises the new-run wizard from deck source through request review.</summary>
public sealed class AgentRunSetupWizardTests : BunitContext
{
    private const string Focus = "Blazor._internal.domWrapper.focus";
    private const string Url = "https://archidekt.com/decks/123";
    private static readonly Guid CommanderId = Guid.Parse("b3694291-47f0-4644-8d9c-24587506ad3a");
    private static readonly Guid CandidateId = Guid.Parse("4b830bf7-ac68-4ebc-8f48-cba2b9c13269");
    private static readonly Guid UnapprovedCandidateId = Guid.Parse("0155b760-5d08-4b4b-9e2d-d12a024a6358");

    private static readonly CommanderCardChoice AddedCard = new(
        Guid.Parse("5f2cf485-f97b-4302-b384-1a603a8a86b7"), "Sword of the Animist");
    private readonly FakeCommanderCardFinder _finder = new();
    private readonly ManualAgentTimeProvider _clock = new();

    /// <summary>Sets up focus calls, the card finder, and its clock.</summary>
    public AgentRunSetupWizardTests()
    {
        JSInterop.SetupVoid(Focus, _ => true).SetVoidResult();
        Services.AddSingleton<ICommanderCardFinder>(_finder);
        Services.AddSingleton<TimeProvider>(_clock);
    }

    [Fact]
    public void DraftDeck_UrlEnter_ShowsSummaryBeforeContinue()
    {
        var requests = new List<AgentDraftRunSpecRequest>();
        var wizard = OpenWizard(requests.Add);

        Assert.Equal(new[] { "Deck URL", "Pasted decklist" },
            wizard.FindAll("select option").Select(option => option.TextContent));
        Assert.Equal("Url", ((AngleSharp.Html.Dom.IHtmlSelectElement)wizard.Find("select")).Value);
        Assert.Empty(wizard.FindAll("textarea"));
        AssertHint(wizard, "Draft deck", "Enter a deck URL or decklist.");
        AssertHint(wizard, "Continue", "Draft the deck before you continue.");

        var field = wizard.Find("input[type=url]");
        field.Input(Url);
        AssertHint(wizard, "Continue", "Draft the deck before you continue.");
        Assert.Empty(requests);
        wizard.Find("input[type=url]").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        var request = Assert.Single(requests);
        Assert.Equal(AgentDraftDeckSourceKind.Url, request.SourceKind);
        Assert.Equal(Url, request.Source);
        Assert.Contains("Step 1 of 4", wizard.Markup);
        Assert.Contains("Imported cards: 1", wizard.Markup);
        Assert.Contains("Unresolved card: Unknown card", wizard.Markup);
        Assert.Contains("Skipped card: Another card", wizard.Markup);

        Button(wizard, "Continue").Click();
        Assert.Contains("Step 2 of 4", wizard.Markup);
        Assert.Single(requests);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("Tab")]
    public void DraftDeck_UrlNonEnterKey_DoesNotDraft(string key)
    {
        var requests = new List<AgentDraftRunSpecRequest>();
        var wizard = OpenWizard(requests.Add);
        wizard.Find("input[type=url]").Input(Url);

        wizard.Find("input[type=url]").KeyDown(new KeyboardEventArgs { Key = key });

        Assert.Empty(requests);
        AssertHint(wizard, "Continue", "Draft the deck before you continue.");
    }

    [Fact]
    public void DraftDeck_SourceChanges_ClearsSummaryAndKeepsSourceKindsSeparate()
    {
        var requests = new List<AgentDraftRunSpecRequest>();
        var wizard = OpenWizard(requests.Add);
        DraftUrl(wizard);
        wizard.Find("input[type=url]").Input(Url + "4");
        Assert.DoesNotContain("Imported cards:", wizard.Markup);
        AssertHint(wizard, "Continue", "Draft the deck before you continue.");
        Button(wizard, "Draft deck").Click();
        wizard.Find("select").Change("DecklistText");

        Assert.Empty(wizard.FindAll("input[type=url]"));
        Assert.Empty(wizard.Find("textarea").TextContent);
        Assert.DoesNotContain("Imported cards:", wizard.Markup);
        AssertHint(wizard, "Continue", "Draft the deck before you continue.");
        wizard.Find("textarea").Input("1 Commander");
        Button(wizard, "Draft deck").Click();

        Assert.Equal(AgentDraftDeckSourceKind.DecklistText, requests[2].SourceKind);
        Assert.Equal("1 Commander", requests[2].Source);
        wizard.Find("select").Change("Url");
        AssertHint(wizard, "Draft deck", "Enter a deck URL or decklist.");
        AssertHint(wizard, "Continue", "Draft the deck before you continue.");
    }

    [Fact]
    public void DraftDeck_WarningsAndOwnerSettings_ShowsOnlyWarnings()
    {
        const string warning = "Unresolved card: Unknown card";
        const string lineageSetting = "You may change analyze.maxLineageDepth (default 4), and must remove it when changing the mode from Analyze.";
        const string poolSetting = "An omitted pool mode seals OriginalOnly, so candidates is refused with UnsupportedPool.";
        var import = SuccessfulDraft();
        var wizard = OpenWizard(import: () => import with
        {
            Value = import.Value! with
            {
                Warnings = [warning],
                OwnerSettings = [lineageSetting, poolSetting]
            }
        });

        DraftUrl(wizard);

        Assert.Contains(warning, wizard.Markup);
        Assert.DoesNotContain(lineageSetting, wizard.Markup);
        Assert.DoesNotContain(poolSetting, wizard.Markup);
    }

    [Fact]
    public void DraftDeck_LegalityWarning_ShowsSeparateGroupAndEncodesCardName()
    {
        var wizard = OpenWizard(import: () => DraftWithLegality(new()
        {
            Code = "banned-in-commander",
            Cards = ["<em>Island & Swamp</em>"],
            Count = 1
        }));

        DraftUrl(wizard);

        var heading = wizard.FindAll("h3").Single(item => item.TextContent == "Legality check");
        var group = heading.ParentElement!;
        Assert.Contains("These are warnings only. You can continue.", group.TextContent);
        Assert.Contains("Banned in Commander: <em>Island & Swamp</em>.", group.TextContent);
        Assert.Empty(group.QuerySelectorAll("em"));
        Assert.Contains("Unresolved card: Unknown card", wizard.Markup);
        Assert.DoesNotContain("Unresolved card: Unknown card", group.TextContent);

        Button(wizard, "Continue").Click();

        Assert.DoesNotContain("Legality check", wizard.Markup);
        Assert.DoesNotContain("Unresolved card: Unknown card", wizard.Markup);
    }

    [Fact]
    public void DraftDeck_NoLegalityWarnings_HidesLegalityGroup()
    {
        var wizard = OpenWizard();

        DraftUrl(wizard);

        Assert.DoesNotContain("Legality check", wizard.Markup);
        Assert.DoesNotContain("These are warnings only. You can continue.", wizard.Markup);
    }

    [Theory]
    [InlineData(AgentMode.Tune, 90, true)]
    [InlineData(AgentMode.Tune, 110, true)]
    [InlineData(AgentMode.Build, 90, false)]
    [InlineData(AgentMode.Build, 110, true)]
    [InlineData(AgentMode.Trim, 90, true)]
    [InlineData(AgentMode.Trim, 110, false)]
    public void DraftDeck_DeckSizeWarning_FollowsDraftMode(AgentMode mode, int size, bool shown)
    {
        var wizard = OpenWizard(state: new AgentRunDraftState { Mode = mode },
            import: () => DraftWithLegality(new() { Code = "deck-size", Cards = [], Count = 0, Total = size }));

        DraftUrl(wizard);

        Assert.Equal(shown, wizard.Markup.Contains($"This list has {size} cards including commanders.", StringComparison.Ordinal));
        Assert.Equal(shown, wizard.Markup.Contains("Legality check", StringComparison.Ordinal));
    }

    [Fact]
    public void DraftDeck_SecondDraft_ReplacesLegalityWarnings()
    {
        var drafts = new Queue<AgentWorkbenchResult<AgentRunSpecDraft>>(
        [
            DraftWithLegality(new() { Code = "duplicate-cards", Cards = ["First card"], Count = 1 }),
            DraftWithLegality(new() { Code = "duplicate-cards", Cards = ["Second card"], Count = 1 })
        ]);
        var wizard = OpenWizard(import: drafts.Dequeue);

        DraftUrl(wizard);
        Assert.Contains("More than one copy: First card.", wizard.Markup);
        Button(wizard, "Draft deck").Click();

        Assert.DoesNotContain("First card", wizard.Markup);
        Assert.Contains("More than one copy: Second card.", wizard.Markup);
    }

    [Fact]
    public void DraftDeck_FailedRedraft_ClearsLegalityWarnings()
    {
        var drafts = new Queue<AgentWorkbenchResult<AgentRunSpecDraft>>(
        [
            DraftWithLegality(new() { Code = "duplicate-cards", Cards = ["First card"], Count = 1 }),
            AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(Guid.NewGuid(), "Draft failed.")
        ]);
        var wizard = OpenWizard(import: drafts.Dequeue);

        DraftUrl(wizard);
        Assert.Contains("More than one copy: First card.", wizard.Markup);
        Button(wizard, "Draft deck").Click();

        Assert.Contains("Draft failed.", wizard.Markup);
        Assert.DoesNotContain("Legality check", wizard.Markup);
        Assert.DoesNotContain("First card", wizard.Markup);
    }

    [Fact]
    public void InitializeRun_LegalityWarnings_LeaveNavigationEnabledAndSubmitSameRequest()
    {
        var withoutWarnings = SuccessfulDraft();
        var withWarnings = AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.NewGuid(),
            withoutWarnings.Value! with
            {
                LegalityWarnings = [new() { Code = "duplicate-cards", Cards = ["Island"], Count = 1 }]
            }, "Draft ready.");

        Assert.Equal(Submit(withoutWarnings), Submit(withWarnings));

        string Submit(AgentWorkbenchResult<AgentRunSpecDraft> import)
        {
            AgentInitializeRunRequest? request = null;
            var wizard = OpenWizard(initialize: value => request = value, import: () => import);
            DraftUrl(wizard);
            Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));
            Button(wizard, "Continue").Click();
            wizard.FindAll("select")[0].Change("Trim");
            Button(wizard, "Continue").Click();
            Button(wizard, "Continue").Click();
            Assert.False(Button(wizard, "Initialize run").HasAttribute("disabled"));
            Button(wizard, "Initialize run").Click();
            Assert.NotNull(request);
            return System.Text.Json.JsonSerializer.Serialize(request);
        }
    }

    private static AgentWorkbenchResult<AgentRunSpecDraft> DraftWithLegality(AgentDraftLegalityNotice notice) =>
        AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.NewGuid(),
            SuccessfulDraft().Value! with { LegalityWarnings = [notice] }, "Draft ready.");

    [Fact]
    public void Continue_NoRulesetMetadata_HidesRulesetLine()
    {
        var wizard = OpenConstraints();

        Assert.DoesNotContain("Commander ruleset:", wizard.Find("fieldset").TextContent);
    }

    [Fact]
    public void Continue_DraftWithRulesetId_ShowsRulesetId()
    {
        const string rulesetId = "commander-fixture";
        var import = SuccessfulDraft();
        var draft = import.Value!;
        var wizard = OpenWizard(import: () => import with
        {
            Value = draft with
            {
                Spec = draft.Spec with
                {
                    ToolSettings = draft.Spec.ToolSettings with { CommanderRulesetId = rulesetId }
                }
            }
        });
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[0].Change("Trim");
        Button(wizard, "Continue").Click();

        Assert.Contains($"Commander ruleset: {rulesetId}", wizard.Find("fieldset").TextContent);
    }

    [Theory]
    [InlineData("commander-fixture", "", "Commander ruleset: commander-fixture")]
    [InlineData("", "2026-01-15", "Game Changer list date: 2026-01-15")]
    [InlineData("commander-fixture", "2026-01-15", "Commander ruleset: commander-fixture · 2026-01-15")]
    public void Continue_RulesetMetadata_ShowsOnlyProvidedValues(string rulesetId, string catalogDate, string expected)
    {
        var import = SuccessfulDraft();
        var draft = import.Value!;
        var wizard = OpenWizard(import: () => import with
        {
            Value = draft with
            {
                Spec = draft.Spec with
                {
                    ToolSettings = draft.Spec.ToolSettings with
                    {
                        CommanderRulesetId = rulesetId,
                        GameChangerCatalogEffectiveDate = catalogDate
                    }
                }
            }
        });
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[0].Change("Trim");
        Button(wizard, "Continue").Click();

        var line = Assert.Single(wizard.FindAll("fieldset p"), paragraph =>
            paragraph.TextContent.StartsWith("Commander ruleset:", StringComparison.Ordinal)
            || paragraph.TextContent.StartsWith("Game Changer list date:", StringComparison.Ordinal));
        Assert.Equal(expected, line.TextContent.Trim());
    }

    [Fact]
    public void ChangeMode_TrimWith105Cards_ShowsImportedTargetAndCutCounts()
    {
        var hint = ShowTrimHint(105);

        Assert.Matches(@"\b105\b", hint);
        Assert.Matches(@"\b100\b", hint);
        Assert.Matches(@"\b5\b", hint);
    }

    [Fact]
    public void ChangeMode_TrimWith101Cards_ShowsSingularCutCount()
    {
        var hint = ShowTrimHint(101);

        Assert.Contains("Cut 1 card.", hint);
        Assert.DoesNotContain("1 cards", hint);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(99)]
    public void ChangeMode_TrimAtOrBelowTarget_ShowsNothingToCut(int cardCount)
    {
        var hint = ShowTrimHint(cardCount);

        Assert.Contains("nothing to cut", hint, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Continue_TuneAndTrim_RequiresExplicitPoolAndApproval()
    {
        var wizard = OpenWizard();
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();

        Assert.Equal(new[] { "Tune", "Trim" }, wizard.Find("select").QuerySelectorAll("option")
            .Select(option => option.TextContent));
        AssertHint(wizard, "Continue", "Choose a candidate pool to continue.");
        Assert.Equal("", Assert.Single(wizard.FindAll("select")[1].QuerySelectorAll("option[selected]")).GetAttribute("value"));
        wizard.FindAll("select")[1].Change("AllLegal");
        Assert.Equal("AllLegal", Assert.Single(wizard.FindAll("select")[1].QuerySelectorAll("option[selected]")).GetAttribute("value"));
        AssertHint(wizard, "Continue", "Approve the all-legal card pool to continue.");
        wizard.Find("input[type=checkbox]").Change(true);
        Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));

        wizard.FindAll("select")[1].Change("OriginalOnly");
        wizard.FindAll("select")[1].Change("AllLegal");
        Assert.False(wizard.Find("input[type=checkbox]").HasAttribute("checked"));
        AssertHint(wizard, "Continue", "Approve the all-legal card pool to continue.");

        wizard.FindAll("select")[1].Change("ApprovedList");
        AssertHint(wizard, "Continue", "Approve at least one candidate card to continue.");
        wizard.Find("input[type=checkbox]").Change(true);
        Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));

        wizard.FindAll("select")[0].Change("Trim");
        var option = Assert.Single(wizard.FindAll("select")[1].QuerySelectorAll("option"));
        Assert.Equal("Original cards only", option.TextContent);
        Assert.Equal("OriginalOnly", ((AngleSharp.Html.Dom.IHtmlSelectElement)wizard.FindAll("select")[1]).Value);
        Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));
        wizard.FindAll("select")[0].Change("Tune");
        AssertHint(wizard, "Continue", "Choose a candidate pool to continue.");
        Assert.Equal("", Assert.Single(wizard.FindAll("select")[1].QuerySelectorAll("option[selected]")).GetAttribute("value"));
    }

    [Fact]
    public void Continue_ChangedSource_RequiresAllLegalReapproval()
    {
        var wizard = OpenWizard();
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("AllLegal");
        wizard.Find("input[type=checkbox]").Change(true);
        Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));

        Button(wizard, "Back").Click();
        wizard.Find("input[type=url]").Input(Url + "4");
        Button(wizard, "Draft deck").Click();
        Button(wizard, "Continue").Click();

        Assert.False(wizard.Find("input[type=checkbox]").HasAttribute("checked"));
        AssertHint(wizard, "Continue", "Approve the all-legal card pool to continue.");
        wizard.Find("input[type=checkbox]").Change(true);
        Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));
    }

    [Fact]
    public void InitializeRun_ApprovedListAndEditedConstraints_EmitsExactSpec()
    {
        AgentInitializeRunRequest? request = null;
        var wizard = OpenWizard(initialize: value => request = value);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("ApprovedList");
        Assert.Equal(2, wizard.FindAll("input[type=checkbox]").Count);
        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        Button(wizard, "Continue").Click();

        wizard.FindAll("input[type=number]")[0].Input("2");
        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        wizard.Find("input:not([type])").Input("Core package");
        wizard.FindAll("input[type=checkbox]")[1].Change(true);
        wizard.FindAll("input[type=number]")[1].Input("3");
        wizard.Find("textarea").Change("Prioritize ramp.");
        Button(wizard, "Continue").Click();
        Button(wizard, "Initialize run").Click();

        Assert.NotNull(request);
        var spec = request.Spec;
        var commander = Assert.Single(spec.InitialDeck);
        Assert.Equal(AgentPoolMode.ApprovedList, spec.PoolMode);
        Assert.Collection(spec.ApprovedPool,
            card => Assert.Equal(commander, card),
            card =>
            {
                Assert.Equal(CandidateId, card.CardId);
                Assert.Equal(1, card.Quantity);
                Assert.Equal(AgentZone.MainDeck, card.Zone);
            });
        Assert.Equal(2, spec.Constraints.GameChangerCap);
        Assert.Equal(commander, Assert.Single(spec.Constraints.LockedCards));
        var package = Assert.Single(spec.Constraints.RequiredPackages);
        Assert.Equal("Core package", package.Id);
        Assert.Equal(commander, Assert.Single(package.Cards));
        var goal = Assert.Single(spec.Goals);
        Assert.Equal(AgentGoalKind.Bracket, goal.Kind);
        Assert.Equal(AgentGoalUnit.Count, goal.Unit);
        Assert.Equal(AgentGoalDirection.Increase, goal.Direction);
        Assert.Equal(3m, goal.Floor);
        Assert.Equal("Prioritize ramp.", spec.InitialStrategy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitializeRun_DefaultOrEditedBudget_EmitsReviewedTuneRequest(bool edit)
    {
        AgentInitializeRunRequest? request = null;
        var wizard = OpenWizard(initialize: value => request = value);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("AllLegal");
        wizard.Find("input[type=checkbox]").Change(true);
        Button(wizard, "Continue").Click();
        Button(wizard, "Continue").Click();

        var fields = wizard.FindAll("input[type=number]");
        Assert.Equal(new[] { "30", "10", "5", "240" }, fields.Select(field => field.GetAttribute("value")));
        if (edit)
        {
            wizard.FindAll("input[type=number]")[0].Input("13");
            wizard.FindAll("input[type=number]")[1].Input("6");
            wizard.FindAll("input[type=number]")[2].Input("2");
            wizard.FindAll("input[type=number]")[3].Input("0");
            AssertHint(wizard, "Initialize run", "Enter a duration of at least one minute.");
            wizard.FindAll("input[type=number]")[3].Input("90");
        }
        Button(wizard, "Initialize run").Click();

        Assert.NotNull(request);
        Assert.Null(request.Spec.RunId);
        Assert.Equal(AgentMode.Tune, request.Spec.Mode);
        Assert.Equal(AgentPoolMode.AllLegal, request.Spec.PoolMode);
        Assert.True(request.Spec.ApproveAllLegal);
        Assert.Equal("Ramp", Assert.Single(request.Spec.CanonicalCards[CommanderId].Categories!));
        Assert.Equal(edit ? 13 : 30, request.Budget.Observations);
        Assert.Equal(edit ? 6 : 10, request.Budget.Proposals);
        Assert.Equal(edit ? 2 : 5, request.Budget.AcceptedRevisions);
        Assert.Equal(TimeSpan.FromMinutes(edit ? 90 : 240), request.Budget.Duration);
    }

    /// <summary>Checks the Continue hint for each invalid numeric constraint.</summary>
    [Theory]
    [InlineData(0, "-1", "Game Changer cap must be 0 or more.")]
    [InlineData(1, "0", "Bracket floor must be from 1 to 5.")]
    [InlineData(1, "6", "Bracket floor must be from 1 to 5.")]
    public void Continue_InvalidNumericConstraint_ShowsHint(int field, string value, string hint)
    {
        var wizard = OpenConstraints();
        wizard.FindAll("input[type=number]")[field].Input(value);

        AssertHint(wizard, "Continue", hint);
    }

    /// <summary>Checks that either half of a required package needs the other.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Continue_IncompleteRequiredPackage_ShowsHint(bool enterName)
    {
        var wizard = OpenConstraints();
        if (enterName)
        {
            wizard.Find("input:not([type])").Input("Ramp");
        }
        else
        {
            wizard.FindAll("input[type=checkbox]")[1].Change(true);
        }

        AssertHint(wizard, "Continue", "Enter a package name and select its cards, or clear both.");
    }

    /// <summary>Checks that the valid endpoints allow navigation.</summary>
    [Theory]
    [InlineData("1")]
    [InlineData("5")]
    public void Continue_NumericConstraintAtBoundary_OpensBudget(string floor)
    {
        var wizard = OpenConstraints();
        wizard.FindAll("input[type=number]")[0].Input("0");
        wizard.FindAll("input[type=number]")[1].Input(floor);

        Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));
        Button(wizard, "Continue").Click();
        Assert.Contains("Step 4 of 4", wizard.Markup);
    }

    /// <summary>Checks hours, mixed hours and minutes, and minutes only.</summary>
    [Theory]
    [InlineData("240", "That is 4 h.")]
    [InlineData("90", "That is 1 h 30 m.")]
    [InlineData("45", "That is 45 m.")]
    public void DurationHelper_ValidDuration_ShowsHoursAndMinutes(string value, string expected)
    {
        var wizard = OpenBudget();
        wizard.FindAll("input[type=number]")[3].Input(value);

        Assert.Contains(expected, wizard.Markup);
    }

    /// <summary>Checks that every budget field rejects unusable input until corrected.</summary>
    [Theory]
    [InlineData(0, "")]
    [InlineData(0, "2147483648")]
    [InlineData(1, "")]
    [InlineData(1, "2147483648")]
    [InlineData(2, "")]
    [InlineData(2, "2147483648")]
    [InlineData(3, "")]
    [InlineData(3, "2147483648")]
    [InlineData(3, "invalid")]
    public void InitializeRun_UnusableBudgetText_BlocksStaleValueUntilCorrected(int field, string invalid)
    {
        var requests = new List<AgentInitializeRunRequest?>();
        var wizard = OpenBudget(requests.Add);
        wizard.FindAll("input[type=number]")[field].Input("12");
        Assert.False(Button(wizard, "Initialize run").HasAttribute("disabled"));

        wizard.FindAll("input[type=number]")[field].Input(invalid);
        Assert.DoesNotContain("That is ", wizard.Markup);
        AssertHint(wizard, "Initialize run", field == 3
            ? "Enter a duration of at least one minute."
            : "Enter nonnegative budget counts.");
        var button = Button(wizard, "Initialize run");
        button.RemoveAttribute("disabled");
        button.Click();
        Assert.Empty(requests);

        wizard.FindAll("input[type=number]")[field].Input("7");
        Assert.False(Button(wizard, "Initialize run").HasAttribute("disabled"));
        Button(wizard, "Initialize run").Click();
        var request = Assert.Single(requests);
        Assert.NotNull(request);
        Assert.Equal(7, field switch
        {
            0 => request.Budget.Observations,
            1 => request.Budget.Proposals,
            2 => request.Budget.AcceptedRevisions,
            _ => (int)request.Budget.Duration.TotalMinutes
        });
    }

    /// <summary>Checks that each negative count blocks initialization.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InitializeRun_NegativeLimit_ShowsHint(int field)
    {
        var wizard = OpenBudget();
        wizard.FindAll("input[type=number]")[field].Input("-1");

        AssertHint(wizard, "Initialize run", "Enter nonnegative budget counts.");
    }

    /// <summary>Checks that zero counts are included in the submitted budget.</summary>
    [Fact]
    public void InitializeRun_ZeroLimits_SubmitsZeroCounts()
    {
        AgentInitializeRunRequest? request = null;
        var wizard = OpenBudget(value => request = value);
        for (var field = 0; field < 3; field++)
        {
            wizard.FindAll("input[type=number]")[field].Input("0");
        }

        Assert.False(Button(wizard, "Initialize run").HasAttribute("disabled"));
        Button(wizard, "Initialize run").Click();
        Assert.NotNull(request);
        Assert.Equal(0, request.Budget.Observations);
        Assert.Equal(0, request.Budget.Proposals);
        Assert.Equal(0, request.Budget.AcceptedRevisions);
    }

    [Fact]
    public void KeepMine_UnknownDraftChangedElsewhere_RequiresLibraryConfirmation()
    {
        const string hint = "To keep your version, first tick \"I checked the run library and the run is not there\".";
        var draft = new AgentRunDraftState
        {
            Import = SuccessfulDraft(),
            InitializePhase = AgentRunInitializePhase.Unknown
        };
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.InitialStep, 4)
            .Add(p => p.DraftChangedElsewhere, true)
            .Add(p => p.HideLoadOtherVersion, true));

        Assert.True(Button(wizard, "Keep mine").HasAttribute("disabled"));
        var notice = wizard.FindAll("p[role=alert]").Single(p => p.TextContent == "This draft was changed in another window.");
        Assert.Equal(hint, notice.NextElementSibling?.TextContent.Trim());

        draft.LibraryChecked = true;
        wizard.Render();
        Assert.DoesNotContain(hint, wizard.Find("section[aria-labelledby=run-setup-heading]").TextContent);
        Assert.False(Button(wizard, "Keep mine").HasAttribute("disabled"));

        draft.InitializePhase = default;
        draft.LibraryChecked = false;
        wizard.Render();
        Assert.DoesNotContain(hint, wizard.Find("section[aria-labelledby=run-setup-heading]").TextContent);
        Assert.False(Button(wizard, "Keep mine").HasAttribute("disabled"));
    }

    /// <summary>Checks that missing provider permissions are visible without blocking initialization.</summary>
    [Fact]
    public void Review_NoPermissions_ShowsRefusalNotesAndKeepsInitializeEnabled()
    {
        var draft = new AgentRunDraftState
        {
            Import = SuccessfulDraft(),
            Pool = AgentPoolMode.OriginalOnly
        };
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.InitialStep, 4)
            .Add(p => p.CanInitialize, true));

        Assert.Equal("Before you initialize", wizard.Find("h3 + ul").PreviousElementSibling!.TextContent);
        var notes = wizard.FindAll("h3 + ul > li").Select(item => item.TextContent);
        Assert.Contains("Cut Lab, mana base, analysis, comparison, bracket and combo lookup need the Card name permission for both Spellbook and Scryfall. Without both, the agent's requests for them will be refused in this run.", notes);
        Assert.Contains("Card discovery needs the Card name or Commander name permission for Scryfall. Without one, the agent's card discovery requests will be refused in this run.", notes);
        Assert.False(Button(wizard, "Initialize run").HasAttribute("disabled"));
    }

    /// <summary>Checks that review notices use the submitted goals and the current budget input.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review_AddedGoalAndBudgetEdits_UpdatesNoticeList(bool improveCastability)
    {
        var draft = new AgentRunDraftState
        {
            Import = SuccessfulDraft(),
            Pool = AgentPoolMode.OriginalOnly,
            ImproveCastability = improveCastability
        };
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.InitialStep, 4)
            .Add(p => p.CanInitialize, true));

        Assert.Equal("Before you initialize", wizard.Find("h3 + ul").PreviousElementSibling!.TextContent);
        const string noGoals = "This run has no goals. Proposals will not be measured against any goal.";
        const string noObservations = "Observations is 0. Goals are not measured.";
        Assert.Equal(!improveCastability, wizard.FindAll("h3 + ul > li").Any(item => item.TextContent == noGoals));

        wizard.FindAll("input[type=number]")[0].Input("0");
        Assert.Contains(wizard.FindAll("h3 + ul > li"), item => item.TextContent == noObservations);

        wizard.FindAll("input[type=number]")[0].Input("");
        Assert.DoesNotContain(wizard.FindAll("h3 + ul > li"), item => item.TextContent == noObservations);
        AssertHint(wizard, "Initialize run", "Enter nonnegative budget counts.");
    }

    /// <summary>Checks the hint on each button disabled while initialization is pending.</summary>
    [Fact]
    public async Task InitializeRun_RequestPending_LinksDisabledButtonsToHint()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var draft = new AgentRunDraftState
        {
            Import = SuccessfulDraft(),
            Pool = AgentPoolMode.OriginalOnly
        };
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.InitialStep, 4)
            .Add(p => p.CanInitialize, true)
            .Add(p => p.OnInitialize, (AgentInitializeRunRequest? _) => completion.Task));

        Task pending = Task.CompletedTask;
        await wizard.InvokeAsync(() =>
        {
            pending = Button(wizard, "Initialize run").ClickAsync(new MouseEventArgs());
        });

        try
        {
            const string hint = "Wait for the current request to finish.";
            Assert.True(wizard.Find("fieldset").HasAttribute("disabled"));
            AssertHint(wizard, "Initialize run", hint);
            foreach (var label in new[] { "Cancel", "Back" })
            {
                var description = Button(wizard, label).GetAttribute("aria-describedby");
                Assert.Equal(hint, wizard.Find($"#{description}").TextContent.Trim());
            }
        }
        finally
        {
            completion.SetResult();
            await pending;
        }
    }

    /// <summary>Checks focus targets for forward and backward navigation.</summary>
    [Fact]
    public void Navigate_StepChanges_FocusesCurrentLegendAfterInitialRender()
    {
        var wizard = OpenWizard();
        Assert.Equal("-1", wizard.Find("fieldset > legend").GetAttribute("tabindex"));
        Assert.Empty(JSInterop.Invocations[Focus]);
        DraftUrl(wizard);

        AssertFocus("Continue", 1);
        wizard.FindAll("select")[0].Change("Trim");
        AssertFocus("Continue", 2);
        AssertFocus("Continue", 3);
        AssertFocus("Back", 4);
        AssertFocus("Back", 5);
        AssertFocus("Back", 6);

        void AssertFocus(string button, int callCount)
        {
            Button(wizard, button).Click();
            var legend = wizard.Find("fieldset > legend");
            Assert.Equal("-1", legend.GetAttribute("tabindex"));
            var calls = JSInterop.Invocations[Focus];
            Assert.Equal(callCount, calls.Count);
            calls.Last().Arguments[0].ShouldBeElementReferenceTo(legend);
        }
    }

    [Fact]
    public void Navigate_FocusDisconnect_StillChangesStep()
    {
        JSInterop.SetupVoid(Focus, _ => true)
            .SetException(new Microsoft.JSInterop.JSDisconnectedException("The circuit disconnected."));
        var wizard = OpenWizard();
        DraftUrl(wizard);

        Button(wizard, "Continue").Click();

        Assert.Contains("Step 2 of 4", wizard.Markup);
        Assert.Single(JSInterop.Invocations[Focus]);
    }

    [Fact]
    public void Navigate_FocusJsException_StillChangesStep() =>
        AssertNavigationWithFocusFailure(new Microsoft.JSInterop.JSException("Focus failed."));

    [Fact]
    public void Navigate_FocusInvalidOperation_StillChangesStep() =>
        AssertNavigationWithFocusFailure(new InvalidOperationException("Focus is unavailable."));

    private void AssertNavigationWithFocusFailure(Exception exception)
    {
        JSInterop.SetupVoid(Focus, _ => true).SetException(exception);
        var wizard = OpenWizard();
        DraftUrl(wizard);

        Button(wizard, "Continue").Click();

        Assert.Contains("Step 2 of 4", wizard.Markup);
        Assert.Single(JSInterop.Invocations[Focus]);
    }

    [Fact]
    public void Continue_RedraftedSourceWithoutPreviouslyApprovedCandidate_RequiresCandidateApproval()
    {
        var import = SuccessfulDraft();
        var first = import.Value!;
        var second = first with
        {
            Spec = first.Spec with
            {
                CandidateBoards = [first.Spec.CandidateBoards!.Single() with { CardIds = [UnapprovedCandidateId] }]
            }
        };
        var drafts = new Queue<AgentWorkbenchResult<AgentRunSpecDraft>>(
            [import, AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.NewGuid(), second, "Draft ready.")]);
        var wizard = OpenWizard(import: drafts.Dequeue);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("ApprovedList");
        wizard.Find("input[type=checkbox]").Change(true);

        Button(wizard, "Back").Click();
        Button(wizard, "Draft deck").Click();
        Button(wizard, "Continue").Click();

        var candidate = Assert.Single(wizard.FindAll("input[type=checkbox]"));
        Assert.False(candidate.HasAttribute("checked"));
        AssertHint(wizard, "Continue", "Approve at least one candidate card to continue.");
    }

    [Fact]
    public void Continue_RedraftedSourceWithAllLegalApproval_RequiresAllLegalReapproval()
    {
        var wizard = OpenWizard();
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("AllLegal");
        wizard.Find("input[type=checkbox]").Change(true);

        Button(wizard, "Back").Click();
        Button(wizard, "Draft deck").Click();
        Button(wizard, "Continue").Click();

        Assert.False(wizard.Find("input[type=checkbox]").HasAttribute("checked"));
        AssertHint(wizard, "Continue", "Approve the all-legal card pool to continue.");
    }

    [Fact]
    public void Continue_ApprovedIdMissingFromCandidates_RequiresAndReviewsOnlyPresentApproval()
    {
        var state = new AgentRunDraftState();
        var wizard = OpenWizard(state: state);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("ApprovedList");
        state.ApprovedCards.Add(Guid.NewGuid());
        wizard.Render();

        AssertHint(wizard, "Continue", "Approve at least one candidate card to continue.");

        wizard.Find("input[type=checkbox]").Change(true);
        Button(wizard, "Continue").Click();
        Button(wizard, "Continue").Click();

        var label = wizard.FindAll("dt").Single(term => term.TextContent.Trim() == "Approved cards");
        var value = label.NextElementSibling;
        Assert.NotNull(value);
        Assert.Equal("dd", value.LocalName);
        Assert.Equal("Candidate", value.TextContent.Trim());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Continue_ChangedPoolOrMode_RequiresCandidateReapproval(bool changeMode)
    {
        var state = new AgentRunDraftState();
        var wizard = OpenWizard(state: state);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("ApprovedList");
        wizard.Find("input[type=checkbox]").Change(true);

        if (changeMode)
        {
            wizard.FindAll("select")[0].Change("Trim");
            Assert.Empty(state.ApprovedCards);
            wizard.FindAll("select")[0].Change("Tune");
        }
        else
        {
            wizard.FindAll("select")[1].Change("OriginalOnly");
        }

        wizard.FindAll("select")[1].Change("ApprovedList");

        Assert.All(wizard.FindAll("input[type=checkbox]"), checkbox => Assert.False(checkbox.HasAttribute("checked")));
        Assert.Empty(state.ApprovedCards);
        AssertHint(wizard, "Continue", "Approve at least one candidate card to continue.");
    }

    [Fact]
    public void DraftDeck_UnresolvedCards_ShowsScrubbedCappedNamesOutsideTechnicalDetails()
    {
        var failure = AgentCliFailuresTests.CreateDraftFailure("""
            {
              "code":"unresolved-cards",
              "message":"Unresolved initial deck cards",
              "unresolvedCards":["First Missing Card","<img src=x>","/home/owner/private-card",
                "Fourth Missing Card","Fifth Missing Card","Sixth Missing Card","Seventh Missing Card"]
            }
            """);
        var state = new AgentRunDraftState();
        var wizard = OpenWizard(_ => state.ImportFailure = failure, state: state,
            import: () => AgentWorkbenchResult<AgentRunSpecDraft>.Rejected(failure.CorrelationId, failure.Sentence, null));

        DraftUrl(wizard);

        var details = wizard.FindAll("[role=alert] details").Single(element =>
            element.QuerySelector("summary")?.TextContent == "Technical details");
        var notice = details.ParentElement!;
        var visible = string.Join(" ", notice.Children.Where(element => element.LocalName != "details")
            .Select(element => element.TextContent));
        Assert.Contains("Some card names were not recognised.", visible);
        Assert.Contains("First Missing Card", visible);
        Assert.Contains("<img src=x>", visible);
        Assert.Contains("<path>", visible);
        Assert.Contains("Fourth Missing Card", visible);
        Assert.Contains("Fifth Missing Card", visible);
        Assert.Contains("and 2 more", visible);
        Assert.DoesNotContain("Sixth Missing Card", visible);
        Assert.DoesNotContain("Seventh Missing Card", visible);
        Assert.Contains("&lt;img", notice.InnerHtml);
        Assert.Null(notice.QuerySelector("img"));
        Assert.DoesNotContain("/home/owner/private-card", notice.InnerHtml);
    }

    [Fact]
    public void DraftDeck_UnresolvedCards_OmitsEmptyAndWhitespaceNames()
    {
        var failure = AgentCliFailuresTests.CreateDraftFailure("""
            {"code":"unresolved-cards","message":"Unresolved initial deck cards","unresolvedCards":["","   ","Sol Rign"]}
            """);
        var state = new AgentRunDraftState();
        var wizard = OpenWizard(_ => state.ImportFailure = failure, state: state,
            import: () => AgentWorkbenchResult<AgentRunSpecDraft>.Rejected(failure.CorrelationId, failure.Sentence, null));

        DraftUrl(wizard);

        var items = wizard.FindAll("[role=alert] > ul > li");
        Assert.Equal("Sol Rign", Assert.Single(items).TextContent);
    }

    [Fact]
    public void ChangeSource_EditedDraftWithStoredFailure_ClearsImportEditsAndFailure()
    {
        var state = new AgentRunDraftState();
        var wizard = OpenWizard(state: state);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("ApprovedList");
        wizard.Find("input[type=checkbox]").Change(true);
        Button(wizard, "Continue").Click();
        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        wizard.Find("input:not([type])").Input("Core package");
        wizard.FindAll("input[type=checkbox]")[1].Change(true);
        Button(wizard, "Back").Click();
        Button(wizard, "Back").Click();
        state.ImportFailure = new("Draft failed.", "draft_failed", Guid.NewGuid(), []);
        state.ApproveAllLegal = true;
        var version = state.SourceVersion;

        wizard.Find("input[type=url]").Input(Url + "4");

        Assert.False(state.ApproveAllLegal);
        Assert.NotEqual(version, state.SourceVersion);
        Assert.Empty(state.ApprovedCards);
        Assert.Empty(state.ProtectedCards);
        Assert.Equal("", state.PackageName);
        Assert.Empty(state.PackageCards);
        Assert.Null(state.ImportFailure);
    }

    [Fact]
    public void DraftOnEnter_DraftingUnavailable_PreservesImportAndCandidateApproval()
    {
        var state = new AgentRunDraftState();
        var requests = new List<AgentDraftRunSpecRequest>();
        var wizard = OpenWizard(requests.Add, state: state);
        DraftUrl(wizard);
        var import = state.Import;
        Assert.NotNull(import);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("ApprovedList");
        wizard.Find("input[type=checkbox]").Change(true);
        Button(wizard, "Back").Click();
        wizard.Render(parameters => parameters.Add(p => p.CanDraft, false));

        wizard.Find("input[type=url]").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.Same(import, state.Import);
        Assert.Equal(CandidateId, Assert.Single(state.ApprovedCards));
        Assert.Single(requests);
    }

    [Fact]
    public void DraftDeck_UnchangedSource_ClearsPreviousDraftBeforeOnDraft()
    {
        const string source = "1 Commander";
        var state = new AgentRunDraftState();
        var import = SuccessfulDraft();
        var observed = CaptureDraftState();
        var wizard = OpenWizard(_ => observed = CaptureDraftState(), state: state, import: () => import);
        wizard.Find("select").Change("DecklistText");
        wizard.Find("textarea").Input(source);
        Button(wizard, "Draft deck").Click();
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("ApprovedList");
        wizard.Find("input[type=checkbox]").Change(true);
        Button(wizard, "Continue").Click();
        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        wizard.Find("input:not([type])").Input("Core package");
        wizard.FindAll("input[type=checkbox]")[1].Change(true);
        Button(wizard, "Back").Click();
        Button(wizard, "Back").Click();
        state.ImportFailure = new("Draft failed.", "draft_failed", Guid.NewGuid(), []);
        state.ApproveAllLegal = true;
        var previousVersion = state.SourceVersion;

        Button(wizard, "Draft deck").Click();

        Assert.Equal(0, observed.ApprovedCardsCount);
        Assert.Equal(0, observed.ProtectedCardsCount);
        Assert.Equal("", observed.PackageName);
        Assert.Equal(0, observed.PackageCardsCount);
        Assert.Null(observed.Import);
        Assert.Null(observed.ImportFailure);
        Assert.True(observed.SourceVersion > previousVersion);
        Assert.False(observed.ApproveAllLegal);
        Assert.Equal(source, observed.Source);
        Assert.Equal(AgentDraftDeckSourceKind.DecklistText, observed.SourceKind);
        Assert.Same(import, state.Import);

        (int ApprovedCardsCount, int ProtectedCardsCount, string PackageName, int PackageCardsCount,
            AgentWorkbenchResult<AgentRunSpecDraft>? Import, AgentCliFailure? ImportFailure,
            int SourceVersion, bool ApproveAllLegal, string Source, AgentDraftDeckSourceKind SourceKind)
            CaptureDraftState() => (state.ApprovedCards.Count, state.ProtectedCards.Count, state.PackageName,
                state.PackageCards.Count, state.Import, state.ImportFailure, state.SourceVersion,
                state.ApproveAllLegal, state.Source, state.SourceKind);
    }

    [Fact]
    public void Continue_ChangedMode_RequiresAllLegalReapproval()
    {
        var state = new AgentRunDraftState();
        var wizard = OpenWizard(state: state);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("AllLegal");
        wizard.Find("input[type=checkbox]").Change(true);

        wizard.FindAll("select")[0].Change("Trim");
        Assert.False(state.ApproveAllLegal);
        wizard.FindAll("select")[0].Change("Tune");
        wizard.FindAll("select")[1].Change("AllLegal");

        Assert.False(wizard.Find("input[type=checkbox]").HasAttribute("checked"));
        AssertHint(wizard, "Continue", "Approve the all-legal card pool to continue.");
    }

    [Fact]
    public void InitializeRun_ImportedAndEditedConstraints_PreservesImportedEntries()
    {
        var imported = SuccessfulDraft().Value!;
        var commander = Assert.Single(imported.Spec.InitialDeck);
        var lockedCard = new AgentCardQuantity { CardId = CandidateId, Zone = AgentZone.MainDeck, Quantity = 1 };
        var importedGoal = new AgentGoal
        {
            Kind = AgentGoalKind.Bracket,
            Unit = AgentGoalUnit.Count,
            Direction = AgentGoalDirection.Increase,
            Floor = 2m
        };
        var importedPackage = new AgentRequiredPackage { Id = "Imported package", Cards = [lockedCard] };
        var import = AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.NewGuid(), imported with
        {
            Spec = imported.Spec with
            {
                InitialDeck = [commander, lockedCard],
                Goals = [importedGoal],
                Constraints = imported.Spec.Constraints with
                {
                    LockedCards = [lockedCard],
                    RequiredPackages = [importedPackage]
                }
            }
        }, "Draft ready.");
        AgentInitializeRunRequest? request = null;
        var wizard = OpenWizard(initialize: value => request = value, import: () => import);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("OriginalOnly");
        Button(wizard, "Continue").Click();

        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        wizard.Find("input:not([type])").Input("New package");
        wizard.FindAll("input[type=checkbox]")[2].Change(true);
        wizard.FindAll("input[type=checkbox]")[4].Change(true);
        Button(wizard, "Continue").Click();
        Button(wizard, "Initialize run").Click();

        Assert.NotNull(request);
        var spec = request.Spec;
        Assert.Contains(importedGoal, spec.Goals);
        Assert.Contains(spec.Goals, goal => goal.Kind == AgentGoalKind.Castability);
        Assert.Contains(lockedCard, spec.Constraints.LockedCards);
        Assert.Contains(commander, spec.Constraints.LockedCards);
        Assert.Contains(importedPackage, spec.Constraints.RequiredPackages);
        var newPackage = Assert.Single(spec.Constraints.RequiredPackages, package => package.Id == "New package");
        Assert.Equal(commander, Assert.Single(newPackage.Cards));
    }

    private string ShowTrimHint(int cardCount)
    {
        var import = SuccessfulDraft();
        var draft = import.Value!;
        var wizard = OpenWizard(import: () => import with
        {
            Value = draft with
            {
                Spec = draft.Spec with
                {
                    InitialDeck =
                    [
                        .. draft.Spec.InitialDeck,
                        new AgentCardQuantity { CardId = CandidateId, Zone = AgentZone.MainDeck, Quantity = cardCount - 1 }
                    ]
                }
            }
        });
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[0].Change("Trim");
        return wizard.Find("fieldset > p").TextContent;
    }

    [Fact]
    public void KeepSearch_NoImport_NoMatchMessage()
    {
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, new AgentRunDraftState())
            .Add(p => p.InitialStep, 3));

        Assert.Equal("Goals and constraints", wizard.Find("legend").TextContent.Trim());
        Assert.DoesNotContain("No cards match.", wizard.Markup);
    }

    [Fact]
    public void KeepSearch_FiltersRowsAndKeepsTicks()
    {
        var draft = ApprovedDraft();
        var result = draft.Import!;
        var imported = result.Value!;
        var mainDeckCard = new AgentCardQuantity { CardId = CandidateId, Quantity = 1, Zone = AgentZone.MainDeck };
        draft.Import = result with
        {
            Value = imported with
            {
                Spec = imported.Spec with
                {
                    InitialDeck = [.. imported.Spec.InitialDeck, mainDeckCard],
                    CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>(imported.Spec.CanonicalCards)
                    {
                        [CandidateId] = new() { Name = "Félidar Retreat" }
                    }
                }
            }
        };

        var saves = 0;
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.InitialStep, 3)
            .Add(p => p.OnDraftChanged, () => { saves++; }));
        wizard.FindAll("label").Single(label => label.TextContent.Trim() == "Protect Félidar Retreat")
            .QuerySelector("input")!.Change(true);

        var savedTicks = saves;
        wizard.Find("input[type=search]").Input("FELIDAR");
        Assert.Contains("Protect Félidar Retreat", wizard.Markup);
        Assert.DoesNotContain("Protect Commander", wizard.Markup);
        Assert.Contains("Include Commander in package", wizard.Markup);

        wizard.Find("input[type=search]").Input("no match");
        Assert.Contains("No cards match.", wizard.Markup);
        Assert.DoesNotContain("Protect Félidar Retreat", wizard.Markup);
        Assert.Contains("Include Félidar Retreat in package", wizard.Markup);

        wizard.Find("input[type=search]").Input("");
        Assert.True(wizard.FindAll("label").Single(label => label.TextContent.Trim() == "Protect Félidar Retreat")
            .QuerySelector("input")!.HasAttribute("checked"));
        Assert.Equal(CandidateId, Assert.Single(draft.ProtectedCards));
        Assert.Equal(savedTicks, saves);
    }

    [Fact]
    public async Task Finder_Unavailable_ContinueWorks()
    {
        var draft = ApprovedDraft();
        var wizard = OpenApproved(draft);
        wizard.Find("textarea").Input(AddedCard.Name);
        var paste = Button(wizard, "Add list").ClickAsync(new MouseEventArgs());
        (await _finder.Resolutions.NextAsync()).Completion.SetException(new HttpRequestException());
        await paste;

        Assert.Contains("Card search is unavailable.", wizard.Markup);
        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        Button(wizard, "Continue").Click();
        Assert.Contains("Step 3 of 4", wizard.Markup);
    }

    [Fact]
    public async Task Continue_OnlyAddedCard_Allowed()
    {
        var draft = ApprovedDraft();
        var wizard = OpenApproved(draft);
        AssertHint(wizard, "Continue", "Approve at least one candidate card to continue.");

        await PasteAddedCard(wizard);

        Assert.Empty(draft.ApprovedCards);
        Button(wizard, "Continue").Click();
        Assert.Contains("Step 3 of 4", wizard.Markup);
    }

    [Fact]
    public async Task Paste_Pending_DisablesNavigation()
    {
        var wizard = OpenApproved(ApprovedDraft());
        wizard.Find("textarea").Input(AddedCard.Name);
        var paste = Button(wizard, "Add list").ClickAsync(new MouseEventArgs());
        var call = await _finder.Resolutions.NextAsync();

        wizard.WaitForAssertion(() =>
        {
            foreach (var button in new[] { "Continue", "Back", "Cancel" })
            {
                AssertHint(wizard, button, "Wait for the current request to finish.");
            }
        });

        call.Completion.SetResult(new([AddedCard], []));
        await paste;
        Assert.All(new[] { "Continue", "Back", "Cancel" }, button =>
            Assert.False(Button(wizard, button).HasAttribute("disabled")));
    }

    [Fact]
    public async Task Review_ListsAddedCards()
    {
        var wizard = OpenApproved(ApprovedDraft());
        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        await PasteAddedCard(wizard);
        OpenReview(wizard);

        var approved = wizard.FindAll("dt").Single(term => term.TextContent == "Approved cards");
        Assert.Equal($"Candidate, {AddedCard.Name}", approved.NextElementSibling!.TextContent);
    }

    [Fact]
    public async Task InitializeRun_AllLegalAfterAdding_LeavesCardsOut()
    {
        AgentInitializeRunRequest? request = null;
        var draft = ApprovedDraft();
        var wizard = OpenApproved(draft, value => request = value);
        await PasteAddedCard(wizard);
        wizard.FindAll("select")[1].Change("AllLegal");
        wizard.Find("input[type=checkbox]").Change(true);
        OpenReview(wizard);
        Button(wizard, "Initialize run").Click();

        var spec = Assert.IsType<AgentInitializeRunRequest>(request).Spec;
        Assert.Equal(AgentPoolMode.AllLegal, spec.PoolMode);
        Assert.Empty(spec.ApprovedPool);
        Assert.False(spec.CanonicalCards.ContainsKey(AddedCard.CardId));
        Assert.DoesNotContain(spec.CandidateBoards!.SelectMany(board => board.CardIds), id => id == AddedCard.CardId);
        Assert.Equal(AddedCard.CardId, Assert.Single(draft.AddedCards).CardId);
    }

    [Fact]
    public async Task ChangeMode_KeepsAddedCards()
    {
        var draft = ApprovedDraft();
        var wizard = OpenApproved(draft);
        await PasteAddedCard(wizard);
        wizard.FindAll("select")[0].Change("Trim");
        Assert.Empty(wizard.FindAll("textarea"));

        wizard.FindAll("select")[0].Change("Tune");
        wizard.FindAll("select")[1].Change("ApprovedList");
        Assert.Equal(AddedCard.CardId, Assert.Single(draft.AddedCards).CardId);
        Assert.Contains($"Remove {AddedCard.Name}", wizard.Markup);
    }

    [Fact]
    public async Task ChangeSource_ClearsAddedCards()
    {
        var draft = ApprovedDraft();
        var wizard = OpenApproved(draft);
        await PasteAddedCard(wizard);
        Button(wizard, "Back").Click();
        wizard.Find("input[type=url]").Input("https://archidekt.com/decks/456");

        Assert.Empty(draft.AddedCards);
        Assert.Null(draft.CommanderColors);
    }

    [Theory]
    [InlineData("restored")]
    [InlineData("full")]
    [InlineData("failed")]
    public void Reimport_AfterTooLargeDraft_RestoresAddedCards(string outcome)
    {
        var original = ApprovedDraft();
        var inDeck = new AgentAddedCard(CommanderId, "Commander");
        var onBoard = new AgentAddedCard(CandidateId, "Candidate");
        var kept = new AgentAddedCard(AddedCard.CardId, AddedCard.Name);
        original.AddedCards.AddRange([kept, inDeck, onBoard]);
        var restored = (AgentRunDraftSnapshot.Capture(original, 2) with { ImportedSpec = null }).Restore();
        Assert.Null(restored.Import);

        var import = SuccessfulDraft();
        if (outcome == "full")
        {
            var imported = import.Value!;
            var identities = new Dictionary<Guid, AgentWorkbenchCardIdentity>(imported.Spec.CanonicalCards);
            var boardIds = new List<Guid> { CandidateId };
            for (var index = 1; index < AgentCostTable.MaxCandidateBoardCards; index++)
            {
                var id = Guid.NewGuid();
                identities.Add(id, new AgentWorkbenchCardIdentity { Name = $"Side-board card {index}" });
                boardIds.Add(id);
            }

            import = import with
            {
                Value = imported with
                {
                    Spec = imported.Spec with
                    {
                        CanonicalCards = identities,
                        CandidateBoards = [new() { Kind = AgentCandidateBoardKind.Maybeboard, CardIds = boardIds }]
                    }
                }
            };
        }
        else if (outcome == "failed")
        {
            import = AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(Guid.NewGuid(), "Import failed.");
        }

        var session = new AgentWorkbenchSessionState { Draft = (restored, 1), SetupVisible = true };
        var runs = new FakeAgentServices(AgentMode.Tune) { DraftOverride = _ => Task.FromResult(import) };
        var setup = new AgentRunSetupCoordinator(runs, session, new AgentCliFailureJournal(),
            NullLogger<AgentRunSetupCoordinator>.Instance);
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, restored)
            .Add(p => p.SetupCoordinator, setup)
            .Add(p => p.CanDraft, true)
            .Add(p => p.InitialStep, 1));

        Button(wizard, "Draft deck").Click();
        Assert.Equal(1, runs.DraftRequests);
        if (outcome == "failed")
        {
            Assert.Equal(new[] { kept, inDeck, onBoard }, restored.AddedCards);
            Assert.Empty(restored.ApprovedCards);
        }
        else
        {
            Assert.Equal(CandidateId, Assert.Single(restored.ApprovedCards));
            if (outcome == "full")
            {
                Assert.Empty(restored.AddedCards);
                Assert.Contains("The list is full. A run can hold 250 side-board and added cards.", wizard.Markup);

                import = SuccessfulDraft();
                Button(wizard, "Draft deck").Click();
                Assert.Equal(2, runs.DraftRequests);
                Assert.DoesNotContain("The list is full. A run can hold 250 side-board and added cards.", wizard.Markup);
            }
            else
            {
                Assert.Equal(kept, Assert.Single(restored.AddedCards));
            }
        }
    }

    [Fact]
    public async Task InitializeRun_AddedCard_InPoolCanonicalAndConsidering()
    {
        AgentInitializeRunRequest? request = null;
        var draft = ApprovedDraft();
        var result = draft.Import!;
        var import = result.Value!;
        draft.Import = result with
        {
            Value = import with
            {
                Spec = import.Spec with
                {
                    CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>
                    {
                        [CommanderId] = new() { Name = "Kenrith, the Returned King" },
                        [CandidateId] = new() { Name = "Arcane Signet" },
                        [UnapprovedCandidateId] = new() { Name = "Command Tower" }
                    }
                }
            }
        };

        var wizard = OpenApproved(draft, value => request = value);
        wizard.FindAll("input[type=checkbox]")[0].Change(true);
        await PasteAddedCard(wizard);
        OpenReview(wizard);
        Button(wizard, "Initialize run").Click();

        var emitted = Assert.IsType<AgentInitializeRunRequest>(request);
        var json = AgentWorkbenchSpecJson.SerializeSpec(emitted.Spec);
        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "added-card-spec.json"));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(json)));

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
        };
        var input = Assert.IsType<AgentCommandRunSpec>(JsonSerializer.Deserialize<AgentCommandRunSpec>(json, options));
        var outcome = AgentRunInitializer.Initialize(input.ToRequest("budget.json"), new FixtureBudget(emitted.Budget),
            DateTimeOffset.UnixEpoch, () => "fixture-ruleset");
        Assert.Null(outcome.Error);
        Assert.NotNull(outcome.Spec);
        Assert.Contains(outcome.Spec.Pool.Entries, entry => entry.CardId == AddedCard.CardId &&
            entry.Zone == AgentZone.MainDeck && entry.Quantity == 1);
        Assert.Contains(outcome.Spec.CandidateBoards!, board => board.Kind == AgentCandidateBoardKind.Considering &&
            board.CardIds.Contains(AddedCard.CardId));
    }

    private static AgentRunDraftState ApprovedDraft() => new()
    {
        Source = Url,
        Import = SuccessfulDraft(),
        Pool = AgentPoolMode.ApprovedList,
        CommanderColors = []
    };

    private IRenderedComponent<RunSetupWizard> OpenApproved(AgentRunDraftState draft,
        Action<AgentInitializeRunRequest?>? initialize = null) => Render<RunSetupWizard>(parameters => parameters
        .Add(p => p.Draft, draft)
        .Add(p => p.InitialStep, 2)
        .Add(p => p.CanInitialize, true)
        .Add(p => p.OnInitialize, (AgentInitializeRunRequest? request) => initialize?.Invoke(request)));

    private async Task PasteAddedCard(IRenderedComponent<RunSetupWizard> wizard)
    {
        wizard.Find("textarea").Input(AddedCard.Name);
        var paste = Button(wizard, "Add list").ClickAsync(new MouseEventArgs());
        var call = await _finder.Resolutions.NextAsync();
        Assert.Equal(AddedCard.Name, Assert.Single(call.Input.Names));
        call.Completion.SetResult(new([AddedCard], []));
        await paste;
    }

    private static void OpenReview(IRenderedComponent<RunSetupWizard> wizard)
    {
        Button(wizard, "Continue").Click();
        Button(wizard, "Continue").Click();
    }

    private sealed class FixtureBudget(AgentBudget budget) : IAgentUserBudgetFiles
    {
        public AgentUserBudgetFile Read(string path) => new()
        {
            ContentHash = new string('a', 64),
            Limits = budget
        };
    }

    private IRenderedComponent<RunSetupWizard> OpenConstraints(Action<AgentInitializeRunRequest?>? initialize = null)
    {
        var wizard = OpenWizard(initialize: initialize);
        DraftUrl(wizard);
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[0].Change("Trim");
        Button(wizard, "Continue").Click();
        return wizard;
    }

    private IRenderedComponent<RunSetupWizard> OpenBudget(Action<AgentInitializeRunRequest?>? initialize = null)
    {
        var wizard = OpenConstraints(initialize);
        Button(wizard, "Continue").Click();
        return wizard;
    }

    internal static AgentWorkbenchResult<AgentRunSpecDraft> SuccessfulDraft() =>
        AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.NewGuid(), new()
        {
            Spec = new()
            {
                SchemaVersion = 1,
                RunId = Guid.NewGuid(),
                Mode = AgentMode.Tune,
                PoolMode = AgentPoolMode.OriginalOnly,
                Commanders =
                [
                    new()
                    {
                        CardId = CommanderId,
                        Slot = 1
                    }
                ],
                InitialDeck =
                [
                    new()
                    {
                        CardId = CommanderId,
                        Zone = AgentZone.CommandZone,
                        Quantity = 1
                    }
                ],
                CandidateBoards =
                [
                    new()
                    {
                        Kind = AgentCandidateBoardKind.Maybeboard,
                        CardIds = [CandidateId, UnapprovedCandidateId]
                    }
                ],
                KnowledgeSource = AgentProvider.Local,
                CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>
                {
                    [CommanderId] = new()
                    {
                        Name = "Commander",
                        Categories = ["Ramp"]
                    },
                    [CandidateId] = new() { Name = "Candidate" },
                    [UnapprovedCandidateId] = new() { Name = "Unapproved candidate" }
                }
            },
            Warnings = ["Unresolved card: Unknown card", "Skipped card: Another card"]
        }, "Draft ready.");

    private IRenderedComponent<RunSetupWizard> OpenWizard(Action<AgentDraftRunSpecRequest>? inspect = null,
        Action<AgentInitializeRunRequest?>? initialize = null, AgentRunDraftState? state = null,
        Func<AgentWorkbenchResult<AgentRunSpecDraft>>? import = null)
    {
        var draft = state ?? new AgentRunDraftState();
        return Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.CanDraft, true)
            .Add(p => p.CanInitialize, true)
            .Add(p => p.OnDraft, (AgentDraftRunSpecRequest request) =>
            {
                inspect?.Invoke(request);
                draft.Import = import?.Invoke() ?? SuccessfulDraft();
            })
            .Add(p => p.OnInitialize, (AgentInitializeRunRequest? request) => initialize?.Invoke(request)));
    }

    private static void DraftUrl(IRenderedComponent<RunSetupWizard> wizard)
    {
        wizard.Find("input[type=url]").Input(Url);
        Button(wizard, "Draft deck").Click();
    }

    private static void AssertHint(IRenderedComponent<RunSetupWizard> wizard, string label, string text)
    {
        var button = Button(wizard, label);
        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal(text, wizard.Find($"#{button.GetAttribute("aria-describedby")}").TextContent.Trim());
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<RunSetupWizard> wizard, string label) =>
        wizard.FindAll("button").Single(button => button.TextContent.Trim() == label);
}
