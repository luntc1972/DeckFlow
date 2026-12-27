using Bunit;
using DeckFlow.Studio.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using DeckFlow.Studio.Shared;

namespace DeckFlow.Studio.Tests;

/// <summary>
/// bUnit tests for NavMenu.razor.
/// Covers A3 (SUI-04): grouped Studio navigation with all existing hrefs preserved.
/// </summary>
public sealed class NavMenuTests : BunitContext
{
    /// <summary>Registers the scoped navigation rail state for component renders.</summary>
    public NavMenuTests()
    {
        Services.AddScoped<NavRailState>();
        JSInterop.Setup<string>("studioTheme.get").SetResult(StudioTheme.Light);
    }

    // ── A3: Primary links and content pipeline destinations ──────────────────

    [Fact]
    public void NavMenu_Renders_DecorativeBrandLogo()
    {
        var cut = Render<NavMenu>();
        var brand = cut.Find("a.navbar-brand");
        var logo = cut.Find("a.navbar-brand > img.studio-brand-logo");
        Assert.Equal("img/deckflow-studio-icon.svg", logo.GetAttribute("src"));
        Assert.Equal("", logo.GetAttribute("alt"));
        Assert.Equal("DeckFlow Studio", brand.TextContent.Trim());
        Assert.Equal(logo, brand.FirstElementChild);
    }

    [Fact]
    public void NavMenu_HasNoProdSyncLinks()
    {
        var cut = Render<NavMenu>();
        foreach (var route in new[] { "direct-push", "pull-from-prod", "reconcile", "git-body-coverage", "data-coverage" })
        {
            Assert.Empty(cut.FindAll($"a[href='{route}']"));
        }

        foreach (var route in new[] { "creator-style", "creator-profile", "youtube-export" })
        {
            cut.Find($"a[href='{route}']");
        }
    }

    [Fact]
    public void NavMenu_Renders_HomeLink()
    {
        var cut = Render<NavMenu>();
        cut.Find("a[href='']");
    }

    [Fact]
    public void NavMenu_Renders_GuideLink()
    {
        var cut = Render<NavMenu>();
        cut.Find("a[href='guide']");
    }

    [Fact]
    public void NavMenu_Renders_HarvestLink()
    {
        var cut = Render<NavMenu>();
        cut.Find("a[href='harvest']");
    }

    [Fact]
    public void NavMenu_Renders_HarvestCreatorsLink()
    {
        var cut = Render<NavMenu>();
        var link = cut.Find("a[href='creators']");
        Assert.Equal("Harvest Creators", link.TextContent.Trim());
    }

    [Fact]
    public void NavMenu_Renders_ReviewLink()
    {
        var cut = Render<NavMenu>();
        cut.Find("a[href='review']");
    }

    [Fact]
    public void NavMenu_Renders_PublishLink()
    {
        var cut = Render<NavMenu>();
        cut.Find("a[href='publish']");
    }

    // ── A3: Harvest Exclusions contains Skipped and Blocked ─────────────────────

    [Fact]
    public void NavMenu_Renders_SkippedLink()
    {
        var cut = Render<NavMenu>();
        cut.Find("a[href='skipped']");
    }

    [Fact]
    public void NavMenu_Renders_BlockedLink()
    {
        var cut = Render<NavMenu>();
        cut.Find("a[href='blocked']");
    }

    // ── A3: Section headers appear in order ─────────────────────────────────

    [Fact]
    public void NavMenu_Renders_SectionHeadersInOrder()
    {
        var cut = Render<NavMenu>();
        var headers = cut.FindAll(".nav-section-header").Select(header => header.TextContent.Trim());

        Assert.Equal(new[] { "Content Pipeline", "Creator Style", "Deck Agent", "Tools", "Harvest Exclusions" }, headers);
    }

    // ── A3/91-07: All destinations are present (count check) ──────────────────

    [Fact]
    public void NavMenu_Renders_AllFourteenDestinations()
    {
        var cut = Render<NavMenu>();
        var navLinks = cut.FindAll("nav a.nav-link");
        // Home, Workflow Guide, Harvest Creators, Harvest, Review, Publish, Published,
        // Creator Profile, Deck Builders, Creator Style, Agent Workbench, YouTube Export, Skipped, Blocked = 14
        Assert.Equal(14, navLinks.Count);
        cut.Find("a[href='published']");
        cut.Find("a[href='creator-profile']");
        cut.Find("a[href='deck-builders']");
        cut.Find("a[href='creator-style']");
    }

    // ── A3: Links appear in section order ──────

    [Fact]
    public void NavMenu_LinksAppearInSectionOrder()
    {
        var cut = Render<NavMenu>();
        var hrefs = cut.FindAll("nav a.nav-link").Select(link => link.GetAttribute("href"));

        Assert.Equal(new[]
        {
            "", "guide", "creators", "harvest", "review", "publish", "published",
            "creator-profile", "deck-builders", "creator-style", "agent-workbench", "youtube-export", "skipped", "blocked"
        }, hrefs);
    }

    // ── F-02: Collapse control is keyboard-complete and close-only ────────────

    [Fact]
    public void NavMenuIconStyles_TogglerIcon_DisablesBootstrapBackgroundImage()
    {
        var css = AgentWorkbenchPolishTests.ReadStudioCss("Shared", "NavMenu.razor.css");

        Assert.Matches(@"\.navbar-toggler-icon\s*\{[^}]*\bbackground-image:\s*none;", css);
    }

    [Fact]
    public void NavMenuIconStyles_BeforePseudoElement_DrawsOuterBars()
    {
        var css = AgentWorkbenchPolishTests.ReadStudioCss("Shared", "NavMenu.razor.css");

        Assert.Matches(@"\.navbar-toggler-icon::before,\s*\.navbar-toggler-icon::after\s*\{[^}]*\bborder-block-start:\s*2px solid currentColor;", css);
        Assert.Matches(@"\.navbar-toggler-icon::before\s*\{[^}]*\binset-block:\s*20%;[^}]*\bborder-block-end:\s*2px solid currentColor;", css);
    }

    [Fact]
    public void NavMenu_Toggler_StartsCollapsed_AndAnnouncesIt()
    {
        var cut = Render<NavMenu>();
        var toggler = cut.Find(".navbar-toggler");

        Assert.Equal("false", toggler.GetAttribute("aria-expanded"));
        Assert.Equal("studio-nav-menu", toggler.GetAttribute("aria-controls"));
    }

    [Fact]
    public void NavMenu_Wrapper_CarriesTheAriaControlsTargetId()
    {
        var cut = Render<NavMenu>();
        var wrapper = cut.Find("#studio-nav-menu");

        Assert.True(wrapper.ClassList.Contains("collapse"));
    }

    [Fact]
    public void NavMenu_ClickingToggler_Expands()
    {
        var cut = Render<NavMenu>();

        cut.Find(".navbar-toggler").Click();

        Assert.Equal("true", cut.Find(".navbar-toggler").GetAttribute("aria-expanded"));
        Assert.False(cut.Find("#studio-nav-menu").ClassList.Contains("collapse"));
    }

    [Fact]
    public void NavMenu_ClickingTogglerTwice_ReturnsToCollapsed()
    {
        var cut = Render<NavMenu>();
        var toggler = cut.Find(".navbar-toggler");

        toggler.Click();
        toggler.Click();

        Assert.Equal("false", toggler.GetAttribute("aria-expanded"));
        Assert.True(cut.Find("#studio-nav-menu").ClassList.Contains("collapse"));
    }

    [Fact]
    public void NavMenu_ClickingWrapperWhileCollapsed_DoesNotOpenIt()
    {
        var cut = Render<NavMenu>();

        cut.Find("#studio-nav-menu").Click();

        Assert.True(cut.Find("#studio-nav-menu").ClassList.Contains("collapse"));
        Assert.Equal("false", cut.Find(".navbar-toggler").GetAttribute("aria-expanded"));
    }

    /// <summary>Checks the desktop toggle's accessible state and click behavior.</summary>
    [Fact]
    public void RailToggle_ReflectsTheStateAndTogglesIt()
    {
        var cut = Render<NavMenu>();

        Assert.Equal("studio-nav-menu", cut.Find("button.nav-rail-toggle[type=button]").GetAttribute("aria-controls"));
        Assert.Equal("true", cut.Find(".nav-rail-toggle").GetAttribute("aria-expanded"));
        Assert.Equal("Collapse navigation", cut.Find(".nav-rail-toggle").GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll(".nav-rail-collapsed"));

        cut.Find(".nav-rail-toggle").Click();

        Assert.Equal("false", cut.Find(".nav-rail-toggle").GetAttribute("aria-expanded"));
        Assert.Equal("Expand navigation", cut.Find(".nav-rail-toggle").GetAttribute("aria-label"));
        Assert.Single(cut.FindAll(".nav-rail-collapsed"));
        Assert.True(Services.GetRequiredService<NavRailState>().IsCollapsed("/"));
    }

    /// <summary>Checks that every rail destination retains its text and tooltip.</summary>
    [Fact]
    public void CollapsedRail_RetainsLinkTextsAndTitles()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench");
        var cut = Render<NavMenu>();
        var links = cut.FindAll("nav a.nav-link");

        Assert.Equal(14, links.Count);
        Assert.All(links, link =>
        {
            var label = link.QuerySelector(".nav-link-label");
            Assert.NotNull(label);
            Assert.False(string.IsNullOrWhiteSpace(label.TextContent));
            Assert.Equal(link.TextContent.Trim(), label.TextContent);
            Assert.Equal(label.TextContent, link.GetAttribute("title"));
        });

        Assert.Equal("About", cut.Find("a.nav-footer-link").GetAttribute("title"));
    }

    /// <summary>Checks route defaults and the precedence of an explicit choice.</summary>
    [Fact]
    public async Task Navigation_UsesRouteDefaultUntilOwnerChooses()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        var cut = Render<NavMenu>();

        Assert.Empty(cut.FindAll(".nav-rail-collapsed"));
        await cut.InvokeAsync(() => navigation.NavigateTo("/agent-workbench?run=x"));
        Assert.Single(cut.FindAll(".nav-rail-collapsed"));
        cut.Find(".nav-rail-toggle").Click();

        await cut.InvokeAsync(() =>
        {
            navigation.NavigateTo("/");
            navigation.NavigateTo("/agent-workbench");
        });

        Assert.Empty(cut.FindAll(".nav-rail-collapsed"));
        Assert.Equal("true", cut.Find(".nav-rail-toggle").GetAttribute("aria-expanded"));
    }

}
