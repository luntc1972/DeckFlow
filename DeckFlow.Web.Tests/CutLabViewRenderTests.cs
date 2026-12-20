using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DeckFlow.Core.CutLab;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.ObjectPool;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabViewRenderTests
{
    private static readonly IReadOnlyDictionary<string, CutLabCardTextView> EmptyCardTextByCardName = new Dictionary<string, CutLabCardTextView>(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task ResultView_ThinCheckedTheme_RendersThinThemeNote()
    {
        CutLabCommanderTheme theme = new() { Slug = "theme-a", DeckCount = 2 };
        CutLabViewModel model = BuildTwinBadgeModel() with
        {
            PlanPanel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { CommanderThemes = [theme] }, [theme], false),
        };

        string html = await RenderAsync(model);

        Match note = Regex.Match(html, @"<p([^>]*data-cut-lab-thin-theme-note[^>]*)>(.*?)</p>");
        Assert.True(note.Success);
        Assert.Contains("cut-lab-plan-panel__themes-thin", note.Groups[1].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("cut-lab-plan-panel__themes-unavailable", note.Groups[1].Value, StringComparison.Ordinal);
        Assert.Equal("Theme data too thin (2 decks) — using structural cuts.", System.Net.WebUtility.HtmlDecode(note.Groups[2].Value));
        Assert.DoesNotContain("hidden", note.Groups[1].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_NoThinTheme_RendersHiddenEmptyThinThemeNote()
    {
        CutLabCommanderTheme theme = new() { Slug = "theme-a", DeckCount = 20 };
        CutLabViewModel model = BuildTwinBadgeModel() with
        {
            PlanPanel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { CommanderThemes = [theme] }, [theme], false),
        };

        string html = await RenderAsync(model);

        Match note = Regex.Match(html, @"<p([^>]*data-cut-lab-thin-theme-note[^>]*)>(.*?)</p>");
        Assert.True(note.Success);
        Assert.Contains("cut-lab-plan-panel__themes-thin", note.Groups[1].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("cut-lab-plan-panel__themes-unavailable", note.Groups[1].Value, StringComparison.Ordinal);
        Assert.Empty(note.Groups[2].Value);
        Assert.Contains("hidden", note.Groups[1].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportInstructions_EmptyPool_RenderInsideImportFormOnly()
    {
        const string instructions = "Paste a Moxfield or Archidekt URL, or paste your decklist text, then choose Import pool. Cut Lab is for an oversized pool — 101 to 150 cards plus your commander.";
        string html = await RenderAsync(new CutLabViewModel());
        string importForm = Regex.Match(html, """<form\b[^>]*\bdata-cache-key="cut-lab"[^>]*>[\s\S]*?</form>""").Value;
        string emptyPanel = Regex.Match(html, """<h2>No pool imported yet</h2>[\s\S]*?</section>""").Value;

        Assert.NotEmpty(importForm);
        Assert.NotEmpty(emptyPanel);
        Assert.Contains(instructions, importForm, StringComparison.Ordinal);
        Assert.DoesNotContain(instructions, emptyPanel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RoleFloors_LockableNonemptyGroup_RendersDistinctSynchronizedButton()
    {
        var model = BuildTwinBadgeModel() with
        {
            Pool = [new CutLabPoolCard { Name = "Commander", IsCommander = true, IsLocked = true, Quantity = 1 }],
            RoleGroups =
            [
                new CutLabRoleGroupView { RoleKey = "ramp", DisplayLabel = "Ramp", Members = [new CutLabRoleMemberView { Name = "Sol Ring", IsLocked = true }] },
                new CutLabRoleGroupView { RoleKey = "engines", DisplayLabel = "Engines" },
                new CutLabRoleGroupView { RoleKey = "other", IsLockable = false, Members = [new CutLabRoleMemberView { Name = "Other" }] },
            ],
            FloorRows = [new CutLabFloorRowView { RoleKey = "ramp" }, new CutLabFloorRowView { RoleKey = "engines" }, new CutLabFloorRowView { RoleKey = "other" }],
        };
        string html = await RenderAsync(model);
        Assert.Contains("data-cut-lab-floor-lock-role=\"ramp\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Unlock all Ramp from Role floors\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-cut-lab-floor-lock-role=\"engines\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-cut-lab-floor-lock-role=\"other\"", html, StringComparison.Ordinal);
        Assert.Contains("Lock every card in a role with Lock all in <a href=\"#cut-lab-section-competes\" data-cut-lab-jump-link>How your pool competes</a>.", html, StringComparison.Ordinal);
        foreach ((string oldText, string newText) in new[]
        {
            ("What's protected while you cut", "What's locked while you cut"),
            ("roles protected", "roles fully locked"),
            ("Not yet protected:", "Not yet locked:"),
            ("Protect a role with its", "Lock every card in a role with Lock all"),
            ("then protect the cards that must survive", "then lock the cards that must survive"),
            ("tick a card to protect it", "set the deck's direction and lock key cards"),
            ("rebuilding your protected pool", "rebuilding your locked pool"),
        })
        {
            Assert.DoesNotContain(oldText, System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
            Assert.Contains(newText, System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }
        foreach (string text in new[] { "Lock a card to protect it from future cuts.", "how Cut Lab protects, reorders, and flags", "Commander · Always locked", "data-cut-lab-floor-locked-label>0 locked</span>" })
        {
            Assert.Contains(text, System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ResultView_ReorderedWorkflow_KeepsPoolInsidePlanAndSelectsReviewPool()
    {
        string html = await RenderAsync(BuildTwinBadgeModel());
        string[] names = ["Review pool", "Plan and lock", "Cut", "Check goals", "Export"];
        for (int step = 1; step <= names.Length; step++)
        {
            string tab = Regex.Match(html, $"<button[^>]*id=\"cut-lab-step-tab-{step}\"[^>]*>").Value;
            Assert.Contains($"aria-label=\"{names[step - 1]}\"", tab);
            string selected = step == CutLabSteps.Process ? "true" : "false";
            Assert.Contains($"aria-selected=\"{selected}\"", tab);
        }
        Assert.Equal(5, Regex.Matches(html, "<span class=\"prompt-step-tab__short-label\">").Count);
        int process = html.IndexOf("id=\"cut-lab-step-panel-1\"", StringComparison.Ordinal);
        int plan = html.IndexOf("id=\"cut-lab-step-panel-2\"", StringComparison.Ordinal);
        int decide = html.IndexOf("id=\"cut-lab-step-panel-3\"", StringComparison.Ordinal);
        int goals = html.IndexOf("id=\"cut-lab-step-panel-4\"", StringComparison.Ordinal);
        int planSection = html.IndexOf("id=\"cut-lab-section-plan-panel\"", StringComparison.Ordinal);
        int pool = html.IndexOf("id=\"cut-lab-section-lock-pool\"", StringComparison.Ordinal);
        int rounds = html.IndexOf("id=\"cut-lab-section-cut-rounds\"", StringComparison.Ordinal);
        Assert.True(process < plan && plan < planSection && planSection < pool && pool < decide && decide < rounds && rounds < goals);
        Assert.Contains("id=\"cut-lab-section-competes\"", html[process..plan]);
        Assert.DoesNotContain("<form", html[pool..decide]);
    }

    [Fact]
    public async Task ResultView_FreshImport_HasNoCompletedSteps()
    {
        var model = BuildTwinBadgeModel() with
        {
            CurrentCount = 103,
            StickyBar = new CutLabStickyBarView { CardsRemainingToCut = 3 },
        };
        string html = await RenderAsync(model);
        MatchCollection tabs = Regex.Matches(html, "<button[^>]*id=\"cut-lab-step-tab-[1-5]\"[^>]*>");
        Assert.Equal(5, tabs.Count);
        Assert.All(tabs, tab => Assert.DoesNotContain("is-complete", tab.Value));
    }

    [Fact]
    public async Task ResultView_AboveTarget_DescribesCutCountWithoutRenamingTab()
    {
        string html = await RenderAsync(BuildTwinBadgeModel() with
        {
            CurrentCount = 103,
            StickyBar = new CutLabStickyBarView { CardsRemainingToCut = 3 },
        });
        string cut = Regex.Match(html, "<button[^>]*id=\"cut-lab-step-tab-3\"[^>]*>").Value;
        Assert.Contains("aria-label=\"Cut\"", cut);
        Assert.Contains("aria-describedby=\"cut-lab-step-tab-3-description\"", cut);
        Assert.Matches("<span[^>]*id=\"cut-lab-step-tab-3-description\"[^>]*>3 left</span>", html);
    }

    [Fact]
    public async Task ResultView_WithStepOverride_SelectsOverrideAndRendersFullLabels()
    {
        string html = await RenderAsync(BuildTwinBadgeModel() with { CurrentStepOverride = CutLabSteps.Goals });
        string[] names = ["Review pool", "Plan and lock", "Cut", "Check goals", "Export"];
        for (int step = 1; step <= names.Length; step++)
        {
            string tab = Regex.Match(html, $"<button[^>]*id=\"cut-lab-step-tab-{step}\"[^>]*>.*?</button>", RegexOptions.Singleline).Value;
            Assert.Contains($"aria-selected=\"{(step == CutLabSteps.Goals ? "true" : "false")}\"", tab);
            Assert.Contains($"class=\"prompt-step-tab__label\">{names[step - 1]}</span>", tab);
        }
    }

    [Fact]
    public async Task ResultView_ExhaustedProposals_RendersNothingToCutGuidance()
    {
        CutLabViewModel model = BuildTwinBadgeModel() with
        {
            CurrentCount = 106,
            Proposal = new CutLabProposalView { IsNothingToCut = true },
            StickyBar = new CutLabStickyBarView
            {
                HasStickyBar = true,
                CurrentCount = 106,
                RoundLabel = CutLabCutRoundEngine.SecondPassDeferredLabel,
                CardsRemainingToCut = 6,
            },
        };

        string html = await RenderAsync(model);

        Assert.Contains(">Nothing to cut</p>", html);
        Assert.Matches("""<span[^>]*data-cut-lab-sticky-round[^>]*hidden[^>]*></span>""", html);
        Assert.Matches("""<span[^>]*data-cut-lab-sticky-remaining[^>]*>6 to cut</span>""", html);
        Assert.DoesNotMatch("""<span[^>]*data-cut-lab-sticky-remaining[^>]*hidden""", html);
        Assert.Matches("""<span[^>]*data-cut-lab-sticky-accepted[^>]*hidden[^>]*></span>""", html);
        Assert.Contains(">106/100 cards</span>", html);
        Assert.Contains("No more cards are queued. Use Re-run all rounds to reconsider rejected cards. Use Tune quantities to remove basic land copies, or review your locks and packages to make more cuts available.", html);
    }

    [Fact]
    public async Task ResultView_InformationalGoal_RendersModeNeutralNote()
    {
        CutLabViewModel model = BuildTwinBadgeModel() with
        {
            GoalRows = [new CutLabGoalRowView { IsUncappedInCasual = true }],
        };

        string html = await RenderAsync(model);

        Assert.Contains(">This goal is informational in this play mode.</div>", html);
    }

    [Fact]
    public async Task EmptyState_RendersExpandedIntakeWithoutSummary()
    {
        string html = await RenderAsync(new CutLabViewModel());

        Assert.Contains("<div class=\"cutlab-intake cutlab-intake--empty\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("cutlab-intake-summary", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-cut-lab-intake-summary", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_ErrorResultWithWarnings_RendersWarningBanner()
    {
        const string warning = "Moxfield blocked this request, so sideboard and considering cards were not loaded. Paste the Moxfield export text or use the DeckFlow Bridge extension to include them.";
        string html = await RenderAsync(new CutLabViewModel
        {
            HasResult = false,
            ErrorMessage = "This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead.",
            Warnings = [warning],
        });

        Assert.Contains("class=\"warning-banner\"", html, StringComparison.Ordinal);
        Assert.Contains(warning, html, StringComparison.Ordinal);
        int errorIndex = html.IndexOf("class=\"error-banner", StringComparison.Ordinal);
        int warningIndex = html.IndexOf("class=\"warning-banner\"", StringComparison.Ordinal);
        Assert.True(errorIndex >= 0 && warningIndex > errorIndex);
    }

    [Fact]
    public async Task Render_SuccessResultWithWarnings_RendersSingleWarningBanner()
    {
        const string warning = "Moxfield blocked this request, so sideboard and considering cards were not loaded. Paste the Moxfield export text or use the DeckFlow Bridge extension to include them.";
        string html = await RenderAsync(new CutLabViewModel
        {
            HasResult = true,
            Warnings = [warning],
        });

        Assert.Single(Regex.Matches(html, Regex.Escape(warning)));
    }

    [Fact]
    public async Task ResultState_RendersCollapsedIntakeSummary()
    {
        string html = await RenderAsync(new CutLabViewModel
        {
            HasResult = true,
            IntakeSummaryText = "Atraxa . 100 cards . B4",
        });

        Assert.Contains("<details class=\"cutlab-intake\" data-cut-lab-intake-summary>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<details class=\"cutlab-intake\" data-cut-lab-intake-summary open", html, StringComparison.Ordinal);
        Assert.Contains("Atraxa . 100 cards . B4", html, StringComparison.Ordinal);
        Assert.Contains(">Edit<", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_RendersFloorFeasibilityWarningAfterRoleFloorsHeading()
    {
        var model = BuildTwinBadgeModel() with
        {
            FloorRows =
            [
                new CutLabFloorRowView { RoleKey = "ramp", LockedCount = 2 },
                new CutLabFloorRowView { RoleKey = "engines", LockedCount = 3 },
            ],
            FloorFeasibility = new CutLabFloorFeasibilityResult
            {
                RequiredNonlandSlots = 68,
                AvailableNonlandSlots = 63,
                Deficit = 5,
                LandsFloor = 36,
            },
        };

        string html = await RenderAsync(model);

        int inPoolIndex = html.IndexOf("<th scope=\"col\">In pool</th>", StringComparison.Ordinal);
        int lockedIndex = html.IndexOf("<th scope=\"col\">Locked</th>", StringComparison.Ordinal);
        Assert.True(inPoolIndex >= 0 && lockedIndex > inPoolIndex);
        Assert.True(string.IsNullOrWhiteSpace(html[(inPoolIndex + "<th scope=\"col\">In pool</th>".Length)..lockedIndex]));
        Assert.Contains("<td data-label=\"Locked\">", html, StringComparison.Ordinal);
        Assert.Contains("data-cut-lab-floor-locked-label>2 locked</span>", html, StringComparison.Ordinal);

        int headingIndex = html.IndexOf("<h2>Role floors</h2>", StringComparison.Ordinal);
        int warningIndex = html.IndexOf("data-cut-lab-floor-feasibility", StringComparison.Ordinal);

        Assert.True(headingIndex >= 0 && warningIndex >= 0);
        Assert.True(headingIndex < warningIndex);
    }

    [Fact]
    public async Task ResultView_RendersPlanStepAsEnabledNowThatThePanelIsFilled()
    {
        // Phase 7 reserved this step disabled (e89e2744); Phase 8's plan panel (08-07) now fills
        // it, so the step is enabled while still not "complete" — there is no completion state for
        // a profile that is legitimately all-unchecked.
        string html = await RenderAsync(BuildTwinBadgeModel());

        int planTabEnd = html.IndexOf("aria-label=\"Plan and lock\"", StringComparison.Ordinal);
        Assert.True(planTabEnd >= 0, "The Plan and lock workflow tab should render.");
        string planTab = html.Substring(Math.Max(0, planTabEnd - 300), 300);

        Assert.Contains("aria-disabled=\"false\"", planTab, StringComparison.Ordinal);
        Assert.DoesNotContain("is-complete", planTab, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_RendersPlanPanelInsideNoJsApplyFormWithStrategyCatalog()
    {
        CutLabViewModel model = BuildTwinBadgeModel(
            cardTextByCardName: new Dictionary<string, CutLabCardTextView>(StringComparer.OrdinalIgnoreCase)) with
        {
            PlanPanel = CutLabViewModel.BuildPlanPanel(null, [], false),
        };
        string html = await RenderAsync(model);

        int formStart = html.IndexOf("action=\"/cut-lab/plan-apply\"", StringComparison.Ordinal);
        int panelStart = html.IndexOf("data-cut-lab-plan-panel", StringComparison.Ordinal);

        Assert.True(formStart >= 0 && formStart < panelStart, "The plan panel should be enclosed by its apply form.");
        Assert.Equal(12, html.Split("name=\"PlanStrategies\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("data-cut-lab-plan-zero-notice", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_Archetype_RadioGroupPostsPlanArchetypeInsidePlanForm()
    {
        CutLabViewModel model = BuildTwinBadgeModel() with { PlanPanel = CutLabViewModel.BuildPlanPanel(null, [], false) };
        string html = await RenderAsync(model);
        int formStart = html.IndexOf("action=\"/cut-lab/plan-apply\"", StringComparison.Ordinal);
        int archetypeStart = html.IndexOf("name=\"PlanArchetype\"", StringComparison.Ordinal);
        int archetypeEnd = html.LastIndexOf("name=\"PlanArchetype\"", StringComparison.Ordinal);
        int formEnd = html.IndexOf("</form>", formStart, StringComparison.Ordinal);

        Assert.True(formStart >= 0 && formStart < archetypeStart && archetypeEnd < formEnd, "The archetype radios should be enclosed by the plan apply form.");
        Assert.Equal(8, html.Split("name=\"PlanArchetype\"", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task Render_ArchetypeSuggestion_ReflectsCheckedRowInBadgeAndReasonVisibility()
    {
        CutLabArchetypeSuggestion suggestion = new("turbo-combo", CutLabArchetypeConfidence.High, "Fast mana.");
        CutLabViewModel noChoiceModel = BuildTwinBadgeModel() with { PlanPanel = CutLabViewModel.BuildPlanPanel(null, [], false, suggestion) };
        CutLabViewModel suggestedChoiceModel = BuildTwinBadgeModel() with { PlanPanel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "turbo-combo" }, [], false, suggestion) };
        CutLabViewModel differentChoiceModel = BuildTwinBadgeModel() with { PlanPanel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "stax" }, [], false, suggestion) };

        string noChoiceHtml = await RenderAsync(noChoiceModel);
        string suggestedChoiceHtml = await RenderAsync(suggestedChoiceModel);
        string differentChoiceHtml = await RenderAsync(differentChoiceModel);

        Assert.Matches(new Regex("class=\"cut-lab-plan-panel__badge[^\"]*\" data-cut-lab-archetype-badge=\"suggested\">Suggested", RegexOptions.CultureInvariant), noChoiceHtml);
        Assert.Matches(new Regex("class=\"cut-lab-plan-panel__badge[^\"]* hidden\" data-cut-lab-archetype-badge=\"suggested\">Suggested", RegexOptions.CultureInvariant), suggestedChoiceHtml);
        Assert.Matches(new Regex("class=\"cut-lab-plan-panel__badge[^\"]*\" data-cut-lab-archetype-badge=\"suggested\">Suggested", RegexOptions.CultureInvariant), differentChoiceHtml);
        Assert.DoesNotMatch(new Regex("class=\"cut-lab-plan-panel__badge[^\"]* hidden\" data-cut-lab-archetype-badge=\"suggested\">Suggested", RegexOptions.CultureInvariant), noChoiceHtml);
        Assert.DoesNotMatch(new Regex("class=\"cut-lab-plan-panel__badge[^\"]* hidden\" data-cut-lab-archetype-badge=\"suggested\">Suggested", RegexOptions.CultureInvariant), differentChoiceHtml);
        Assert.Matches(new Regex("<span class=\"\" data-cut-lab-archetype-reason>Why suggested: Fast mana\\.</span>", RegexOptions.CultureInvariant), noChoiceHtml);
        Assert.Matches(new Regex("<span class=\"\" data-cut-lab-archetype-reason>Why suggested: Fast mana\\.</span>", RegexOptions.CultureInvariant), suggestedChoiceHtml);
        Assert.Matches(new Regex("<span class=\"hidden\" data-cut-lab-archetype-reason>Why suggested: Fast mana\\.</span>", RegexOptions.CultureInvariant), differentChoiceHtml);
    }

    [Fact]
    public async Task Render_Archetype_RadioCarriesPresetStrategySlugs()
    {
        CutLabViewModel model = BuildTwinBadgeModel() with { PlanPanel = CutLabViewModel.BuildPlanPanel(null, [], false) };
        string html = await RenderAsync(model);

        Assert.Contains("value=\"stax\"", html, StringComparison.Ordinal);
        Assert.Contains("data-cut-lab-archetype-presets=\"stax\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_Archetype_ThemesUnavailable_StillRendersPicker()
    {
        CutLabViewModel model = BuildTwinBadgeModel() with { PlanPanel = CutLabViewModel.BuildPlanPanel(null, [], true) };

        string html = await RenderAsync(model);

        Assert.Contains("value=\"stax\"", html, StringComparison.Ordinal);
        Assert.Contains("Commander themes couldn't be loaded from EDHREC right now.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_RendersLockPoolStickySummaryWithDistinctTargets()
    {
        var model = new CutLabViewModel
        {
            ActiveTab = DeckPageTab.CutLab,
            HasResult = true,
            IsLegal = true,
            PoolStatusText = "142 cards in pool · 57 locked",
            BoardCounts = new BoardCounts
            {
                MainboardCount = 99,
                SideboardCount = 42,
                MaybeboardCount = 11,
            },
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Commander",
                    Quantity = 1,
                    TypeLine = "Legendary Creature",
                    IsCommander = true,
                    IsLocked = true,
                },
            ],
            RoleListByCardName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = "Commander",
            },
            RoleKeysByCardName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = "commander",
            },
        };

        string html = await RenderAsync(model);

        Assert.Contains("cutlab-sticky-bar cutlab-sticky-bar--pool", html, StringComparison.Ordinal);
        Assert.Contains("data-cut-lab-pool-sticky-count", html, StringComparison.Ordinal);
        Assert.Contains("data-cut-lab-pool-sticky-breakdown", html, StringComparison.Ordinal);
        Assert.Contains("142 cards in pool", html, StringComparison.Ordinal);
        Assert.Contains("57 locked", html, StringComparison.Ordinal);
        Assert.Contains("Main 99", html, StringComparison.Ordinal);
        Assert.Contains("Sideboard 42", html, StringComparison.Ordinal);
        Assert.Contains("Considering/Maybe 11", html, StringComparison.Ordinal);
        Assert.Contains("data-cut-lab-lock-count", html, StringComparison.Ordinal);
        Assert.Contains("Lock a card to protect it from future cuts.", html, StringComparison.Ordinal);
        Assert.Contains("Current (as of your last recalculation)", html, StringComparison.Ordinal);
        Assert.Contains("Re-run all rounds — your accepted cuts are kept", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_RendersLockedTunerRowWithBothStepperButtonsDisabled()
    {
        var model = new CutLabViewModel
        {
            ActiveTab = DeckPageTab.CutLab,
            HasResult = true,
            IsLegal = true,
            Request = new CutLabRequest
            {
                SelectedCommander = "Commander",
                Bracket = 3,
                PlayExperience = "Focused",
            },
            StickyBar = new CutLabStickyBarView
            {
                HasStickyBar = true,
                LockedCount = 2,
                CurrentCount = 99,
                RoundLabel = "Round 1",
                CardsRemainingToCut = 1,
                CutsAcceptedCount = 0,
            },
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Commander",
                    Quantity = 1,
                    TypeLine = "Legendary Creature",
                    IsCommander = true,
                    IsLocked = true,
                },
                new CutLabPoolCard
                {
                    Name = "Relentless Rats",
                    Quantity = 2,
                    TypeLine = "Creature — Rat",
                    IsLocked = true,
                },
            ],
            RoleListByCardName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = "Commander",
                ["Relentless Rats"] = "Engines",
            },
            RoleKeysByCardName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = "commander",
                ["Relentless Rats"] = "engines",
            },
            WorkingListRows =
            [
                new CutLabTunableRowView
                {
                    Name = "Relentless Rats",
                    RoleLabel = "Engines",
                    CurrentQuantity = 2,
                    IsLegalMultiple = true,
                    LegalMax = 10,
                    IsLocked = true,
                },
            ],
        };

        string html = await RenderAsync(model);
        string tunerRowHtml = ExtractRowMarkup(html, "Relentless Rats");

        Assert.Contains("data-cut-lab-tuner-row=\"Relentless Rats\"", tunerRowHtml, StringComparison.Ordinal);
        Assert.Contains("title=\"Relentless Rats is locked - unlock it to adjust quantity\"", tunerRowHtml, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Relentless Rats is locked - unlock it to adjust quantity\"", tunerRowHtml, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(tunerRowHtml, "data-cut-lab-card=\"Relentless Rats\""));
        Assert.Equal(2, CountOccurrences(tunerRowHtml, "title=\"Relentless Rats is locked - unlock it to adjust quantity\""));
    }

    [Fact]
    public async Task RoleGroups_Render_CarryRoleKeyCountSpanAndHiddenEmptyState()
    {
        var model = BuildTwinBadgeModel() with
        {
            RoleGroups =
            [
                new CutLabRoleGroupView
                {
                    RoleKey = "draw",
                    DisplayLabel = "Card draw",
                    CardCount = 2,
                    Members = [new CutLabRoleMemberView { Name = "Forest", Quantity = 2 }],
                },
                new CutLabRoleGroupView { RoleKey = "ramp", DisplayLabel = "Ramp", Members = [] },
            ],
        };
        string html = await RenderAsync(model);
        Assert.Contains("data-cut-lab-group-role=\"draw\"", html);
        Assert.Contains("data-cut-lab-group-count=\"draw\">2</span>", html);
        string empty = Regex.Match(html, "<details[^>]*data-cut-lab-group-role=\"ramp\"[\\s\\S]*?</details>").Value;
        Assert.Matches("class=\"kb-chip-area__chips\" hidden(?:=\"[^\"]*\")?", empty);
        Assert.Contains("No ramp cards detected", empty);
        Assert.DoesNotContain("class=\"kb-chip-area__empty-hint\" hidden", empty);
    }

    [Fact]
    public async Task ResultView_RendersTuneQuantityJumpLinksForLands()
    {
        var model = BuildTwinBadgeModel() with
        {
            RoleGroups =
            [
                new CutLabRoleGroupView
                {
                    RoleKey = "lands",
                    DisplayLabel = "Lands",
                    Members = [new CutLabRoleMemberView { Name = "Forest", Quantity = 10 }],
                },
            ],
            CurrentActualLands = 10,
            CurrentTargetLands = 12,
        };

        string html = await RenderAsync(model);

        Assert.Contains("Change how many copies of each basic land you run in <a href=\"#cut-lab-section-tune\" data-cut-lab-jump-link>Tune quantities</a>.", html, StringComparison.Ordinal);
        Assert.Contains("Adjust basic land copies in <a href=\"#cut-lab-section-tune\" data-cut-lab-jump-link>Tune quantities</a>.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_RendersConstraintsSummaryFromPoolPackagesAndRoleGroups()
    {
        var model = BuildTwinBadgeModel() with
        {
            StickyBar = new CutLabStickyBarView { LockedCount = 2 },
            Pool =
            [
                new CutLabPoolCard { Name = "Sol Ring", Quantity = 1, IsLocked = true },
                new CutLabPoolCard { Name = "Mana Crypt", Quantity = 1, IsLocked = true },
                new CutLabPoolCard { Name = "Card Draw", Quantity = 1 },
            ],
            Packages =
            [
                new CutLabPackage { Id = "fast-mana", Name = "Fast mana", Locked = true },
                new CutLabPackage { Id = "removal", Name = "Removal suite" },
            ],
            RoleGroups =
            [
                new CutLabRoleGroupView
                {
                    RoleKey = "ramp",
                    DisplayLabel = "Ramp",
                    CardCount = 9,
                    Members = [new CutLabRoleMemberView { Name = "Sol Ring", Quantity = 9, IsLocked = true }],
                },
                new CutLabRoleGroupView
                {
                    RoleKey = "draw",
                    DisplayLabel = "Card draw",
                    Members = [new CutLabRoleMemberView { Name = "Card Draw" }],
                },
                new CutLabRoleGroupView { RoleKey = "other", DisplayLabel = "Other", IsLockable = false },
            ],
        };

        string html = await RenderAsync(model);

        Assert.Contains("id=\"cut-lab-section-constraints\"", html, StringComparison.Ordinal);
        Assert.Matches("data-cut-lab-constraints-locked-count[^>]*>2</span>", html);
        Assert.Contains("Ramp · <span data-cut-lab-group-count=\"ramp\">9</span> cards", html, StringComparison.Ordinal);
        Assert.Contains("Sol Ring ×9", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.Contains("Fast mana", html, StringComparison.Ordinal);
        string packageChipHtml = Regex.Match(
            html,
            "<div class=\"kb-chip-area__chips\" data-cut-lab-constraints-package-chips>(.*?)</div>",
            RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("Fast mana", packageChipHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Removal suite", packageChipHtml, StringComparison.Ordinal);
        Assert.Matches("data-cut-lab-lock-card=\"Sol Ring\"[^>]*aria-label=\"Lock Sol Ring to keep it\"", html);
        Assert.Matches("data-cut-lab-constraints-package-count[^>]*>1/2</span>", html);
        Assert.Matches("data-cut-lab-constraints-role-count[^>]*>1/2</span>", html);
        Assert.Contains("Card draw", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_NormalizedComboBadgeKey_RendersComboBadgeForMixedCasePunctuatedTwinName()
    {
        var model = BuildTwinBadgeModel();

        string html = await RenderAsync(model);

        Assert.Contains("cutlab-combo-badge", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_NormalizedComboBadgeKey_AttachesComboContextToRawCardTextEntry()
    {
        var model = BuildTwinBadgeModel(
            cardTextByCardName: new Dictionary<string, CutLabCardTextView>(StringComparer.OrdinalIgnoreCase)
            {
                [HeliodRawName] = new CutLabCardTextView { OracleText = "Whenever you gain life, put a counter." },
            });

        string html = await RenderAsync(model);

        Assert.Contains(
            "\"Heliod, Sun-Crowned\":{\"oracleText\":\"Whenever you gain life, put a counter.\",\"comboContext\":\"Infinite damage\"}",
            html,
            StringComparison.Ordinal);
        Assert.DoesNotContain($"\"{HeliodNormalizedName}\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_NormalizedComboBadgeKey_AttachesComboContextToRawPoolCardWithoutCardText()
    {
        var model = BuildTwinBadgeModel();

        string html = await RenderAsync(model);

        Assert.Contains(
            "\"Heliod, Sun-Crowned\":{\"comboContext\":\"Infinite damage\"}",
            html,
            StringComparison.Ordinal);
        Assert.DoesNotContain($"\"{HeliodNormalizedName}\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_FunctionalTwinsSection_RendersTheHelpNoteCopyVerbatim()
    {
        var model = BuildTwinBadgeModel();

        string html = await RenderAsync(model);

        // Why: the AJAX re-render in wwwroot/ts/cut-lab.ts emits this same sentence, and
        // cut-lab-structural-cardtext.test.ts pins the TypeScript copy. Only the TypeScript side was
        // pinned, so mutating the Razor string alone left every C# and vitest test green and the two
        // copies silently drifted apart. This assertion pins the Razor side, so a one-sided edit to
        // EITHER file now fails. Assert the full sentence, not a prefix: a prefix check would not
        // catch drift in the tail (the "combo-protected" clause).
        Assert.Contains(
            "<p class=\"manabase-help\">Slot Congestion means these cards share the same role, card type, and exact mana value. Treat them as review candidates, not automatic cuts — a card here may also be combo-protected.</p>",
            html,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Why: T-041-03. Pins the absence of the legacy overclaiming copy so a future edit that
    /// reintroduces "Functional twins" or "costliest group" prose fails loudly instead of drifting
    /// back in silently.
    /// </summary>
    [Fact]
    public async Task RenderAsync_FunctionalTwinsSection_DoesNotRenderLegacyWording()
    {
        var model = BuildTwinBadgeModel();

        string html = await RenderAsync(model);

        Assert.DoesNotContain("Functional twins", html, StringComparison.Ordinal);
        Assert.DoesNotContain("costliest group", html, StringComparison.Ordinal);
        Assert.Contains("Slot Congestion", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// Why: T-041-03. The structured Roles field is the presenter/view channel for enumerating
    /// every shared role without parsing Lead's prose — pin that it actually renders.
    /// </summary>
    [Fact]
    public async Task RenderAsync_FunctionalTwinsSection_RendersStructuredRolesLine()
    {
        var model = BuildTwinBadgeModel();

        string html = await RenderAsync(model);

        Assert.Contains(
            "<p class=\"cutlab-finding__roles\">Role: Win conditions</p>",
            html,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_RendersPlanDeltaBadgeOnlyWhenPlanRaisedTheFloor()
    {
        var model = BuildTwinBadgeModel() with
        {
            CommanderFloorsEnabled = true,
            FloorRows =
            [
                new CutLabFloorRowView
                {
                    RoleKey = "engines", DisplayLabel = "Engines", InPoolCount = 5, BracketValue = 4,
                    CommanderValue = null, SupportsCommanderFloor = true, CommanderDisplay = "-", Floor = 6,
                    DefaultValue = 6, PlanDelta = 2, IsUserSet = false, AtFloor = false, SourceLabel = "Bracket",
                    SourceDetail = "Default for B3: 6",
                },
                new CutLabFloorRowView
                {
                    RoleKey = "wincons", DisplayLabel = "Wincons", InPoolCount = 2, BracketValue = 2,
                    CommanderValue = null, SupportsCommanderFloor = false, CommanderDisplay = "n/a", Floor = 2,
                    DefaultValue = 2, PlanDelta = 0, IsUserSet = false, AtFloor = true, SourceLabel = "Bracket",
                    SourceDetail = "Default for B3: 2",
                },
            ],
        };

        string html = await RenderAsync(model);

        Assert.Contains("+2 from plan", ExtractFloorRowMarkup(html, "engines"), StringComparison.Ordinal);
        Assert.DoesNotContain("from plan", ExtractFloorRowMarkup(html, "wincons"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_RendersThemeShareAlongsideDeckCount()
    {
        var model = BuildTwinBadgeModel() with
        {
            PlanPanel = new CutLabPlanPanelView
            {
                ThemeRows =
                [
                    new CutLabPlanThemeRowView
                    {
                        Slug = "aristocrats", DisplayName = "Aristocrats", DeckCount = 340, SharePercent = 42.65,
                        IsChecked = false,
                    },
                ],
                CommanderThemesUnavailable = false,
            },
        };

        string html = await RenderAsync(model);

        Assert.Contains("340 decks (42.7%) on EDHREC", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultView_ReferenceNavigation_RendersDialogAndThreeProposalButtons()
    {
        CutLabViewModel model = BuildTwinBadgeModel() with
        {
            Proposal = new CutLabProposalView
            {
                HasProposal = true,
                CardName = "Forest",
                RoundKey = "test-round",
            },
        };
        string html = await RenderAsync(model);

        Assert.DoesNotContain("cutlab-anchor-nav", html, StringComparison.Ordinal);
        Assert.Matches("<dialog id=\"cut-lab-reference\"[\\s\\S]*?</dialog>\\s*<dialog id=\"cutlab-card-modal\"", html);
        string actions = Regex.Match(html, "<div class=\"cutlab-proposal__pinned-actions\">[\\s\\S]*?</div>").Value;
        MatchCollection buttons = Regex.Matches(actions, "<button type=\"button\"[^>]*aria-haspopup=\"dialog\"[^>]*aria-controls=\"cut-lab-reference\"[^>]*>");
        Assert.Equal(3, buttons.Count);
        foreach (string section in new[] { "role-floors", "structural", "constraints" })
        {
            Assert.Contains($"data-cut-lab-reference-open=\"cut-lab-section-{section}\"", actions, StringComparison.Ordinal);
        }

        string export = Regex.Match(html, "<button[^>]*id=\"cut-lab-step-tab-5\"[^>]*>").Value;
        Assert.Contains("type=\"submit\"", export, StringComparison.Ordinal);
        Assert.Contains("form=\"cut-lab-export-form\"", export, StringComparison.Ordinal);
        Assert.Contains("id=\"cut-lab-section-role-floors\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"cut-lab-section-structural\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"cut-lab-section-constraints\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_MdfcPoolCard_RendersSlashTextAndCanonicalAttributes()
    {
        const string name = "Witch Enchanter // Witch-Blessed Meadow";
        var model = new CutLabViewModel
        {
            ActiveTab = DeckPageTab.CutLab,
            HasResult = true,
            IsLegal = true,
            Pool = [new CutLabPoolCard { Name = name, Quantity = 1, TypeLine = "Creature" }],
            RoleListByCardName = new Dictionary<string, string> { [name] = "Utility" },
            RoleKeysByCardName = new Dictionary<string, string> { [name] = "utility" },
        };

        string html = await RenderAsync(model);

        Assert.Contains(">Witch Enchanter / Witch-Blessed Meadow</button>", html, StringComparison.Ordinal);
        foreach (string attribute in new[] { "data-cut-lab-card", "data-cutlab-card-open", "data-cut-lab-lock-card", "value" })
        {
            Assert.Contains($"{attribute}=\"{name}\"", html, StringComparison.Ordinal);
        }
        Assert.Contains($"aria-label=\"Lock {name} to keep it\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Witch Enchanter // ", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_WithFiftyRestores_SharesRestoreStateWithinPayloadBudget()
    {
        const string stateMarker = "CutLabPayloadSizeFixture";
        string stateJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            fixture = stateMarker,
            cards = Enumerable.Range(1, 100).Select(index => new { name = $"Card {index}", text = new string('x', 512) }),
        });
        CutLabViewModel model = BuildTwinBadgeModel() with
        {
            CutsMade = Enumerable.Range(1, 50)
                .Select(index => new CutLabCutMadeRowView { CardName = $"Cut {index}", RoundKey = "test-round" })
                .ToArray(),
        };

        string baseline = await RenderAsync(model);
        string html = await RenderAsync(model with { CutLabStateJson = stateJson });

        Assert.Equal(50, Regex.Matches(html, "form=\"cut-lab-restore-form\" name=\"CardName\"").Count);
        string restoreForm = Regex.Match(html, "<form[^>]*id=\"cut-lab-restore-form\"[\\s\\S]*?</form>").Value;
        Assert.Contains(stateMarker, restoreForm, StringComparison.Ordinal);
        Assert.Contains("name=\"Decision\" value=\"restore\"", restoreForm, StringComparison.Ordinal);
        int stateBytes = System.Text.Encoding.UTF8.GetByteCount(html)
            - System.Text.Encoding.UTF8.GetByteCount(baseline);
        Assert.InRange(stateBytes, stateJson.Length, 640_000);
    }

    [Fact]
    public async Task RenderAsync_MdfcProposalCutsMadeAndWhatif_RendersSlashTextAndCanonicalValues()
    {
        const string name = "Witch Enchanter // Witch-Blessed Meadow";
        CutLabViewModel model = BuildTwinBadgeModel() with
        {
            Proposal = new CutLabProposalView { HasProposal = true, CardName = name, RoundKey = "test-round" },
            CutsMade = [new CutLabCutMadeRowView { CardName = name, RoundKey = "test-round" }],
            WhatifCardOutOptions = [name],
            Export = new CutLabExportView
            {
                HasExport = true,
                HardBlock = false,
                MoxfieldFullListText = $"1 {name}",
            },
        };

        string html = await RenderAsync(model);

        Assert.Equal(2, Regex.Matches(html, ">Witch Enchanter / Witch-Blessed Meadow</button>").Count);
        Assert.Contains($"name=\"CardName\" value=\"{name}\"", html, StringComparison.Ordinal);
        Assert.Matches($"<option value=\"{Regex.Escape(name)}\"[^>]*>\\s*Witch Enchanter / Witch-Blessed Meadow\\s*</option>", html);
        Assert.Contains($"readonly>1 {name}</textarea>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Witch Enchanter // ", html, StringComparison.Ordinal);
    }

    private const string HeliodRawName = "Heliod, Sun-Crowned";

    private static readonly string HeliodNormalizedName = CutLabCardNames.Normalize(HeliodRawName);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoleOverride_From_ExcludesCommanderAndUnresolvedCards(bool edited)
    {
        var state = new CutLabState
        {
            RoleOverrides = edited ? [new() { Name = "Plains", Added = ["draw"] }] : [],
            Pool = [new() { Name = "Commander", IsCommander = true }, new() { Name = "Plains" }, new() { Name = "Plains" }, new() { Name = "Unknown" }],
        };
        var model = CutLabViewModel.From(new CutLabRequest(), new CutLabProcessResult
        {
            State = state,
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>
            {
                ["Commander"] = ["draw"],
                ["Plains"] = ["lands"],
            },
        });
        var card = Assert.Single(model.RoleOverrideCardsByName).Value;
        Assert.Equal("Plains", card.Name);
        Assert.True(card.IsLand);
        Assert.Equal(edited, card.IsEdited);
        Assert.Same(card, model.RoleOverrideCardsByName["PLAINS"]);
        var data = model.BuildCardModalData();
        Assert.Equal("true", data["Plains"]["roleEditable"]);
        Assert.Equal("true", data["Plains"]["roleLand"]);
        Assert.Equal(edited, data["Plains"].ContainsKey("roleEdited"));
        Assert.Equal(model.RoleListByCardName["Plains"], data["Plains"]["roles"]);
        Assert.Equal("lands", data["Plains"]["roleKeys"]);
        Assert.Equal("draw", data["Commander"]["roleKeys"]);
        Assert.False(data["Commander"].ContainsKey("roleEditable"));
        Assert.False(data.TryGetValue("Unknown", out var unknown) && unknown.Keys.Any(key => key.StartsWith("role", StringComparison.Ordinal)));
        Assert.Equal(CutLabRoleOverrideRules.EditableRoleKeys.Count(key => key != "enablers"), model.RoleOverrideRoleOptions.Count);
        Assert.DoesNotContain(model.RoleOverrideRoleOptions, option => option.Key == "lands");
        Assert.All(model.RoleOverrideRoleOptions, option => Assert.Equal(CutLabRoleAssigner.DisplayLabelFor(option.Key), option.Label));
    }

    [Fact]
    public async Task RoleOverride_Render_ModalFormAndEditedChipExcludeCommander()
    {
        var card = new CutLabRoleOverrideCardView(HeliodRawName, false, true);
        var model = BuildTwinBadgeModel() with
        {
            Pool = [new() { Name = "Commander", IsCommander = true }, new() { Name = HeliodRawName }],
            RoleOverrideCardsByName = new Dictionary<string, CutLabRoleOverrideCardView>(StringComparer.OrdinalIgnoreCase) { [card.Name] = card },
            RoleOverrideRoleOptions = [new("draw", "Card draw")],
            RoleKeysByCardName = new Dictionary<string, string> { [card.Name] = "draw" },
        };
        string html = await RenderAsync(model);
        Assert.Single(Regex.Matches(html, "action=\"/cut-lab/role-override\""));
        string dialog = Regex.Match(html, "<dialog id=\"cutlab-card-modal\"[\\s\\S]*?</dialog>").Value;
        string form = Regex.Match(dialog, "<form[^>]*action=\"/cut-lab/role-override\"[\\s\\S]*?</form>").Value;
        Assert.Contains("data-cut-lab-role-block", dialog);
        Assert.Contains("data-cut-lab-role-chips", dialog);
        Assert.Contains("data-cut-lab-role-suggestions", form);
        Assert.DoesNotContain("<select", dialog);
        Assert.DoesNotContain("<details data-cut-lab-role-add", dialog);
        Assert.Contains("data-cut-lab-role-options", dialog);
        Assert.Contains("data-cut-lab-role-labels", html);
        Assert.DoesNotContain("value=\"Remove\"", form);
        Assert.Contains("__RequestVerificationToken", form);
        foreach (string field in new[] { "CutLabStateJson", "CardName", "Operation" })
        {
            Assert.Contains($"name=\"{field}\"", form);
        }
        Assert.Contains("value=\"Reset\"", form);
        Assert.Contains("[\"draw\",\"Card draw\"]", dialog);
        Assert.DoesNotContain("cut-lab-role-editor", html);
        Assert.DoesNotContain("data-cut-lab-role-edit-card", html);
        Assert.DoesNotContain("Edit roles", html);
        Assert.Single(Regex.Matches(html, ">Edited</span>"));
        string commanderRow = Regex.Match(html, "<tr[^>]*data-cut-lab-card=\"Commander\"[\\s\\S]*?</tr>").Value;
        Assert.DoesNotContain("cutlab-role-edited-chip", commanderRow);
    }

    [Fact]
    public async Task RoleOverride_Render_NoRoleKeys_OmitsModalRoleBlock()
    {
        string html = await RenderAsync(BuildTwinBadgeModel());
        Assert.DoesNotContain("data-cut-lab-role-block", html);
    }

    [Fact]
    public async Task RoleOverride_Render_CommanderOnlyRoles_RendersRoleBlock()
    {
        var model = BuildTwinBadgeModel() with
        {
            RoleKeysByCardName = new Dictionary<string, string> { ["Commander"] = "draw" },
        };
        Assert.Contains("data-cut-lab-role-block", await RenderAsync(model));
    }

    [Fact]
    public void RoleLabelsByKey_From_MapsEveryCanonicalKeyToDisplayLabel()
    {
        var property = typeof(CutLabViewModel).GetProperty("RoleLabelsByKey");
        Assert.NotNull(property);
        var labels = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(property.GetValue(BuildTwinBadgeModel()));
        foreach (string key in CutLabRoleOverrideRules.EditableRoleKeys.Concat(new[] { "lands", "other" }))
        {
            Assert.Equal(CutLabRoleAssigner.DisplayLabelFor(key), labels[key]);
        }
    }

    [Fact]
    public async Task RoleOverride_ModalData_EncodesRolesJson()
    {
        const string roles = "</script><script>alert(1)</script>";
        var card = new CutLabRoleOverrideCardView(HeliodRawName, false, true);
        var model = BuildTwinBadgeModel() with
        {
            RoleOverrideCardsByName = new Dictionary<string, CutLabRoleOverrideCardView> { [card.Name] = card },
            RoleListByCardName = new Dictionary<string, string> { [card.Name] = roles },
            RoleKeysByCardName = new Dictionary<string, string> { [card.Name] = "draw" },
        };
        string html = await RenderAsync(model);
        string script = Regex.Match(html, "<script[^>]*id=\"cutlab-card-text-data\"[\\s\\S]*?</script>").Value;
        Assert.DoesNotContain(roles, html);
        Assert.Contains("\\u003C/script\\u003E", script);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenderAsync_NonCommanderLock_TogglesDecideCallout(bool locked)
    {
        var model = BuildTwinBadgeModel() with
        {
            Pool = [new() { Name = "Commander", IsCommander = true, IsLocked = true }, new() { Name = "Sol Ring", IsLocked = locked }],
        };
        string html = await RenderAsync(model);
        var callout = Regex.Match(html, "<p[^>]*data-cut-lab-lock-callout[^>]*>").Value;
        Assert.NotEmpty(callout);
        Assert.Equal(locked, callout.Contains("hidden", StringComparison.Ordinal));
        Assert.Contains("Only your commander is locked.", html);
    }

    [Fact]
    public async Task RenderAsync_AcceptedMdfcCut_RendersCanonicalSwapShortcutAndSiblingPackagesLink()
    {
        const string name = "Witch Enchanter // Witch-Blessed Meadow";
        var model = BuildTwinBadgeModel() with
        {
            Proposal = new CutLabProposalView { HasProposal = true, CardName = "Pending Card", RoundKey = "test-round" },
            CutsMade = [new CutLabCutMadeRowView { CardName = name, RoundKey = "test-round" }],
        };
        string html = await RenderAsync(model);
        Assert.Contains($"data-cut-lab-swap-card=\"{name}\"", html);
        Assert.DoesNotContain("data-cut-lab-swap-card=\"Pending Card\"", html);
        Assert.Single(Regex.Matches(html, "data-cut-lab-swap-card="));
        Assert.Matches("data-cut-lab-constraints-package-count[^>]*>[^<]*</span>\\s*<span class=\"cutlab-constraints-summary__label\">packages locked</span>\\s*<a[^>]*data-cut-lab-tab-link(?=[\\s>])", html);
    }

    [Fact]
    public async Task RenderAsync_Proposal_RendersHiddenLockButtonWithoutRejectAndLock()
    {
        var model = BuildTwinBadgeModel() with
        {
            Proposal = new CutLabProposalView { HasProposal = true, CardName = "Pending Card", RoundKey = "test-round" },
            Kept = [new CutLabCutMadeRowView { CardName = "Kept Card", RoundKey = "round-1", RoundLabel = "Round 1" }],
            Deferred = [new CutLabCutMadeRowView { CardName = "Deferred Card", RoundKey = "round-2", RoundLabel = "Round 2" }],
        };

        string html = await RenderAsync(model);

        Assert.Matches("<button[^>]*data-cut-lab-proposal-lock[^>]*hidden[^>]*>", html);
        Assert.Matches("cut-lab-section-kept[\\s\\S]*name=\"Decision\" value=\"undo\"[\\s\\S]*data-cut-lab-row-lock=\"Kept Card\"[^>]*hidden", html);
        Assert.Matches("cut-lab-section-deferred[\\s\\S]*name=\"Decision\" value=\"undo\"[\\s\\S]*data-cut-lab-row-lock=\"Deferred Card\"[^>]*hidden", html);
        Assert.DoesNotContain("Reject &amp; lock", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RoleList_HandAndTagRoles_MarksOnlyTagRole()
    {
        CutLabViewModel model = BuildRoleMarkerModel(["draw"]);

        string html = await RenderAsync(model);

        Assert.Matches("""<div class="cutlab-role-list">\s*Ramp (?:·|&#xB7;) Card draw<span class="cutlab-role-list__tag" aria-label="role from oracle tags">(?:◆|&#x25C6;)</span>\s*</div>""", html);
        Assert.Matches("""<span class="cutlab-role-edited-chip">Edited</span>\s*<span class="cutlab-role-tag-chip" title="Role from Scryfall oracle tags: Card draw">Tag role</span>""", html);
        Assert.Matches("""aria-label="Heliod, Sun-Crowned, role from oracle tags"[^>]*>Heliod, Sun-Crowned (?:◆|&#x25C6;)</button>""", html);
        Assert.Single(Regex.Matches(html, """<p class="cutlab-role-group__help">◆ = role from Scryfall oracle tags.</p>""").Cast<Match>());
    }

    [Fact]
    public async Task RoleList_NoTagRoles_PlainTextUnchanged()
    {
        string html = await RenderAsync(BuildRoleMarkerModel());

        Assert.Matches("""<div class="cutlab-role-list">Ramp (?:·|&#xB7;) Card draw</div>""", html);
        Assert.DoesNotContain("cutlab-role-list__tag", html);
        Assert.DoesNotContain("cutlab-role-tag-chip", html);
        Assert.DoesNotContain("role from oracle tags", html);

        string chip = Regex.Match(html, """<button[^>]*class="kb-chip cutlab-role-chip"[^>]*data-cut-lab-chip-card="Heliod, Sun-Crowned"[^>]*>Heliod, Sun-Crowned</button>""").Value;
        Assert.NotEmpty(chip);
        Assert.DoesNotContain("aria-label=", chip);
        Assert.DoesNotContain("◆ = role from Scryfall oracle tags.", html);
    }

    private static CutLabViewModel BuildRoleMarkerModel(IReadOnlyList<string>? tagRoles = null)
    {
        IReadOnlyList<string> roles = ["ramp", "draw"];
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState { Pool = BuildTwinBadgeModel().Pool },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [HeliodRawName] = roles,
            },
        };
        if (tagRoles is not null)
        {
            result = result with
            {
                TagSourcedRolesByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    [HeliodRawName] = tagRoles,
                },
            };
        }

        return CutLabViewModel.From(new CutLabRequest(), result) with
        {
            RoleOverrideCardsByName = new Dictionary<string, CutLabRoleOverrideCardView>
            {
                [HeliodRawName] = new(HeliodRawName, false, true),
            },
        };
    }

    private static CutLabViewModel BuildTwinBadgeModel(IReadOnlyDictionary<string, CutLabCardTextView>? cardTextByCardName = null)
    {
        var twinFinding = new CutLabFindingView
        {
            Kind = CutLabFindingKind.FunctionalTwins,
            Heading = "Slot Congestion",
            Lead = "Three enchantments share the Win conditions role, card type, and exact mana value 3 — treat them as review candidates, not an automatic cut.",
            Evidence = [HeliodRawName],
            Roles = ["Win conditions"],
        };

        return new CutLabViewModel
        {
            ActiveTab = DeckPageTab.CutLab,
            HasResult = true,
            IsLegal = true,
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = HeliodRawName,
                    Quantity = 1,
                    TypeLine = "Legendary Enchantment Creature — God",
                },
            ],
            Findings = [twinFinding],
            FindingGroups =
            [
                new CutLabFindingGroupView
                {
                    Kind = CutLabFindingKind.FunctionalTwins,
                    Heading = "Slot Congestion",
                    Items = [twinFinding],
                },
            ],
            CardTextByCardName = cardTextByCardName ?? EmptyCardTextByCardName,
            ComboBadgeByCardName = new Dictionary<string, CutLabComboBadgeView>(StringComparer.Ordinal)
            {
                [HeliodNormalizedName] = new CutLabComboBadgeView
                {
                    BadgeState = ComboBadgeState.CompletePiece,
                    Context = "Infinite damage",
                },
            },
        };
    }

    private static async Task<string> RenderAsync(CutLabViewModel model)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ObjectPoolProvider, DefaultObjectPoolProvider>();
        services.AddSingleton<DiagnosticListener>(_ => new DiagnosticListener("DeckFlow.Web.Tests"));
        services.AddSingleton<DiagnosticSource>(sp => sp.GetRequiredService<DiagnosticListener>());
        services.AddSingleton<IWebHostEnvironment>(CreateHostingEnvironment());
        services.AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>());
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<DeckFlow.Web.Services.Tools.IToolRegistry, DeckFlow.Web.Services.Tools.ToolRegistry>();
        services.AddSingleton<DeckFlow.Web.Services.FeatureFlags.IFeatureFlagCache>(new FakeFeatureFlagCache());
        services.AddControllersWithViews().AddApplicationPart(typeof(CutLabController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = serviceProvider };

        var actionContext = new ActionContext(
            httpContext,
            new RouteData(new RouteValueDictionary(new Dictionary<string, object?> { ["controller"] = "Deck" })),
            new ActionDescriptor());
        var viewEngine = serviceProvider.GetRequiredService<IRazorViewEngine>();
        var viewResult = viewEngine.FindView(actionContext, "CutLab", isMainPage: false);
        Assert.True(viewResult.Success, $"View 'CutLab' was not found. Searched: {string.Join(", ", viewResult.SearchedLocations ?? Array.Empty<string>())}");

        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        {
            Model = model,
        };

        await using var writer = new StringWriter();
        var viewContext = new ViewContext(
            actionContext,
            viewResult.View!,
            viewData,
            new TempDataDictionary(httpContext, new StubTempDataProvider()),
            writer,
            new HtmlHelperOptions());

        await viewResult.View!.RenderAsync(viewContext);
        return writer.ToString();
    }

    private static IWebHostEnvironment CreateHostingEnvironment()
    {
        var contentRoot = AppContext.BaseDirectory;
        var fileProvider = new NullFileProvider();
        return new TestWebHostEnvironment
        {
            ApplicationName = typeof(CutLabController).Assembly.GetName().Name ?? "DeckFlow.Web",
            ContentRootPath = contentRoot,
            ContentRootFileProvider = fileProvider,
            EnvironmentName = Environments.Development,
            WebRootPath = contentRoot,
            WebRootFileProvider = fileProvider,
        };
    }

    private static int CountOccurrences(string html, string value)
    {
        int count = 0;
        int startIndex = 0;

        while ((startIndex = html.IndexOf(value, startIndex, StringComparison.Ordinal)) >= 0)
        {
            count++;
            startIndex += value.Length;
        }

        return count;
    }

    private static string ExtractRowMarkup(string html, string cardName)
    {
        string marker = $"data-cut-lab-tuner-row=\"{cardName}\"";
        int rowStart = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(rowStart >= 0, $"Could not find tuner row for '{cardName}'.");

        rowStart = html.LastIndexOf("<tr", rowStart, StringComparison.Ordinal);
        Assert.True(rowStart >= 0, $"Could not find opening <tr> for '{cardName}'.");

        int rowEnd = html.IndexOf("</tr>", rowStart, StringComparison.Ordinal);
        Assert.True(rowEnd >= 0, $"Could not find closing </tr> for '{cardName}'.");

        return html.Substring(rowStart, rowEnd + "</tr>".Length - rowStart);
    }

    private static string ExtractFloorRowMarkup(string html, string roleKey)
    {
        string marker = $"data-cut-lab-floor-row=\"{roleKey}\"";
        int rowStart = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(rowStart >= 0, $"Could not find floor row for '{roleKey}'.");

        rowStart = html.LastIndexOf("<tr", rowStart, StringComparison.Ordinal);
        Assert.True(rowStart >= 0, $"Could not find opening <tr> for '{roleKey}'.");

        int rowEnd = html.IndexOf("</tr>", rowStart, StringComparison.Ordinal);
        Assert.True(rowEnd >= 0, $"Could not find closing </tr> for '{roleKey}'.");

        return html.Substring(rowStart, rowEnd + "</tr>".Length - rowStart);
    }

    private sealed class StubTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = string.Empty;
    }
}
