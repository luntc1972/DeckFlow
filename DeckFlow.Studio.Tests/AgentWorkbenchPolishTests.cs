using System.Text.RegularExpressions;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks desktop Workbench presentation through its rendered components.</summary>
public sealed class AgentWorkbenchPolishTests : BunitContext
{
    /// <summary>Registers the sample-data run service for the Workbench.</summary>
    public AgentWorkbenchPolishTests()
    {
        JSInterop.SetupWorkbenchJs();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());
        Services.AddPreviewAgentWorkbench();
    }

    /// <summary>T1 fails on the scaffold because the Tune page renders raw enum identifiers.</summary>
    [Fact]
    public void TunePageUsesDisplayText()
    {
        var markup = RenderTune().Markup;
        foreach (var identifier in new[] { "CommandZone", "MainDeck", "OriginalOnly", "SupervisedOptimization", "PercentagePoints" })
        {
            Assert.DoesNotContain(identifier, markup);
        }

        Assert.Contains("Commander", markup);
        Assert.Contains("Main deck", markup);
    }

    /// <summary>T2 fails on the scaffold because there is no shared display mapping.</summary>
    [Fact]
    public void DisplayTextCoversAllMappedEnums()
    {
        AssertDisplayText<AgentZone>(AgentDisplayText.Format);
        AssertDisplayText<AgentMode>(AgentDisplayText.Format);
        AssertDisplayText<AgentPoolMode>(AgentDisplayText.Format);
        AssertDisplayText<AgentGoalUnit>(AgentDisplayText.Format);
        AssertDisplayText<AgentProvider>(AgentDisplayText.Format);
        AssertDisplayText<AgentEvidenceStatus>(AgentDisplayText.Format);
        AssertDisplayText<AgentEvidenceFreshness>(AgentDisplayText.Format);
        AssertDisplayText<AgentEvidenceCompleteness>(AgentDisplayText.Format);
        AssertDisplayText<AgentEvaluationStoppingReason>(AgentDisplayText.Format);
        AssertDisplayText<AgentDisplayStatus>(AgentDisplayText.Format);
        AssertDisplayText<AgentWorkbenchRunState>(AgentDisplayText.Format);
        AssertDisplayText<AgentAutonomyLevel>(AgentDisplayText.Format);
        AssertDisplayText<AgentGoalKind>(AgentDisplayText.Format);
        AssertDisplayText<AgentCandidateBoardKind>(AgentDisplayText.Format);
        AssertDisplayText<AgentDraftDeckSourceKind>(AgentDisplayText.Format);
        AssertDisplayText<AgentProviderData>(AgentDisplayText.Format);
        Assert.Equal("Swap test", AgentDisplayText.Format(AgentObservationTool.SwapTest));
        AssertDisplayText<AgentObservationTool>(AgentDisplayText.Format);
        AssertDisplayText<AgentWorkbenchOperation>(AgentDisplayText.Format);
    }

    /// <summary>T3 fails on the scaffold because evidence displays a GUID in place of the revision label.</summary>
    [Fact]
    public void EvidenceShowsRevisionLabelWithoutGuid()
    {
        var evidence = RenderTune().Find(".workbench-evidence");
        Assert.Contains("Revision 02", evidence.TextContent);
        Assert.DoesNotMatch(@"\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b", evidence.TextContent);
    }

    /// <summary>Checks that preview mana badges and card markers render in separate elements.</summary>
    [Fact]
    public void DeckCard_PreviewManaCostsAndMarkers_RendersKnownBadgesAndSeparateMarkers()
    {
        var page = RenderTune();
        var rows = page.FindAll(".deck-card-row");
        var row = Assert.Single(rows, candidate => candidate.QuerySelectorAll(".workbench-marker")
            .Any(marker => marker.TextContent == "Protected"));
        Assert.Equal(row, rows[0]);
        Assert.Empty(page.FindAll(".deck-card-cost .mana-first-unknown"));
        Assert.Equal(3, page.FindAll(".deck-card-cost > [role='img']").Count);

        var cost = Assert.Single(row.QuerySelectorAll(".deck-card-cost > [role='img']"));
        Assert.Equal("Mana cost: 3 generic, green", cost.GetAttribute("aria-label"));
        Assert.Equal(new[] { "3", "G" }, cost.QuerySelectorAll(".mana-symbol").Select(badge => badge.TextContent));

        var markers = Assert.Single(row.QuerySelectorAll(".deck-card-markers"));
        Assert.Equal(cost.ParentElement?.ParentElement, markers.ParentElement);
        Assert.Equal(new[] { "Protected", "Required package" },
            markers.QuerySelectorAll(".workbench-marker").Select(marker => marker.TextContent));
    }

    /// <summary>Checks grouped evaluation rows and budget progress values.</summary>
    [Fact]
    public void EvaluationRowsAndBudgetProgressExposeValues()
    {
        var page = RenderTune();
        Assert.Equal(2, page.FindAll(".evaluation-list").Count);
        var gate = page.Find(".evaluation-list[aria-labelledby='workbench-evaluation-gates'] .evaluation-row");
        Assert.Equal("Deck size", gate.QuerySelector(".evaluation-label")!.TextContent.Trim());
        Assert.Contains("Pass", gate.QuerySelector(".gate-status")!.TextContent);
        Assert.Equal("100", gate.QuerySelector(".evaluation-before")!.TextContent);
        Assert.Equal("100", gate.QuerySelector(".evaluation-after")!.TextContent);
        Assert.Equal("count", gate.QuerySelector(".evaluation-unit")!.TextContent);

        var goal = page.Find(".evaluation-list[aria-labelledby='workbench-evaluation-goals'] .evaluation-row");
        Assert.Equal("Early mana", goal.QuerySelector(".evaluation-label")!.TextContent.Trim());
        Assert.Contains("Unknown", goal.QuerySelector(".gate-status")!.TextContent);
        Assert.Equal("65", goal.QuerySelector(".evaluation-before")!.TextContent);
        Assert.Equal("71", goal.QuerySelector(".evaluation-after")!.TextContent);
        Assert.Equal("percentage points", goal.QuerySelector(".evaluation-unit")!.TextContent);
        Assert.Contains("Before 65", goal.QuerySelector(".evaluation-values")!.TextContent);
        Assert.Contains("After 71", goal.QuerySelector(".evaluation-values")!.TextContent);

        var progress = page.FindAll(".budget-row progress");
        Assert.NotEmpty(progress);
        Assert.All(progress, bar =>
        {
            Assert.True(bar.HasAttribute("value"));
            Assert.True(bar.HasAttribute("max"));
        });
    }

    /// <summary>T6 fails on the scaffold because rendered controls lack Bootstrap form classes.</summary>
    [Fact]
    public void TunePageAndWizardUseBootstrapControls()
    {
        AssertFormClasses(RenderTune());
        AssertFormClasses(Render<RunSetupWizard>(parameters => parameters.Add(wizard => wizard.Draft, new AgentRunDraftState())));
    }

    private IRenderedComponent<AgentWorkbench> RenderTune()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/agent-workbench?run=sample-tune");
        return Render<AgentWorkbench>();
    }

    [Fact]
    public void WorkbenchLayout_ShortViewport_PreservesWorkspaceHeightAndPageScroll()
    {
        var css = ReadWorkbenchCss();

        Assert.Matches(@"(?m)^\.workspace\s*\{[^}]*\bmin-height:\s*320px\s*;", css);
        Assert.Matches(@"(?m)^\.workbench-open\s*\{[^}]*\boverflow-y:\s*visible\s*;", css);
    }

    [Fact]
    public void WorkbenchLayout_PhoneWidth_WorkspaceFitsPanels()
    {
        var css = ReadWorkbenchCss();
        var media = Regex.Match(css, @"@media\s*\(max-width:\s*767\.98px\)\s*\{");
        Assert.True(media.Success, "Expected the phone-width media block.");

        var phoneCss = StripCssCommentsAndStrings(ReadBlock(css, media.Index + media.Length - 1));
        var workspace = Regex.Match(phoneCss, @"\.workspace\s*\{([^}]*)\}");
        Assert.True(workspace.Success, "Expected a phone-width workspace rule.");
        var flex = Assert.Single(Regex.Matches(workspace.Groups[1].Value,
            @"(?:^|(?<=;))\s*(flex(?:-grow|-shrink|-basis)?\s*:[^;]*)"));
        Assert.Matches(@"^flex:\s*0 0 auto\s*$", flex.Groups[1].Value);
        Assert.Matches(@"\.workspace-panel\s*\{[^}]*\boverflow:\s*visible\s*;", phoneCss);
        Assert.Matches(@"(?m)^\.workspace\s*\{[^}]*\bflex:\s*1 0 320px\s*;", css[..media.Index]);
    }

    [Fact]
    public void DeckCardRows_AllWidths_UseListAndButtonResets()
    {
        var css = ReadWorkbenchCss();
        const string listReset = @"\.workspace ::deep \.deck-card-list\s*\{[^}]*\blist-style:\s*none;";
        const string buttonReset = @"\.deck-panel ::deep \.deck-card-button\s*\{[^}]*\bbackground:\s*transparent;[^}]*\bborder:\s*1px solid transparent;[^}]*\bcolor:\s*var\(--studio-link\);";
        Assert.Matches(listReset, css);
        Assert.Matches(buttonReset, css);

        foreach (Match media in Regex.Matches(css, @"@media\s*\(min-width:[^{}]*\{"))
        {
            var mediaCss = ReadBlock(css, media.Index + media.Length - 1);
            Assert.DoesNotMatch(listReset, mediaCss);
            Assert.DoesNotMatch(buttonReset, mediaCss);
        }

        var phoneCss = ReadMediaBlock(css, @"@media\s*\(max-width:\s*767\.98px\)\s*\{");
        Assert.Matches(@"\.deck-panel ::deep \.deck-card-markers\s*\{[^}]*\bmargin-block-start:\s*var\(--sp-1\);", phoneCss);
    }

    [Fact]
    public void DeckCardRows_Selected_PreserveLayoutMetrics()
    {
        var css = ReadWorkbenchCss();
        var pressedRules = Regex.Matches(css, @"\.deck-card-button\[aria-pressed=""true""\]\s*\{([^}]*)\}");

        Assert.NotEmpty(pressedRules.Cast<Match>());
        Assert.Matches(@"\bborder-color:\s*var\(--studio-accent\);", pressedRules[0].Groups[1].Value);
        Assert.Matches(@"\bbox-shadow:\s*inset\s+3px\s+0\s+0\s+var\(--studio-accent\);", pressedRules[0].Groups[1].Value);
        var forcedColors = ReadMediaBlock(css, @"@media\s*\(forced-colors:\s*active\)\s*\{");
        Assert.Matches(@"\.deck-card-button\[aria-pressed=""true""\]\s*\{[^}]*\boutline:\s*2px solid Highlight;[^}]*\boutline-offset:\s*-2px;", forcedColors);
        foreach (Match rule in pressedRules)
        {
            Assert.DoesNotMatch(@"(?:^|;)\s*(?:font(?:-weight|-size)?|letter-spacing|padding(?:-[\w-]+)?|border(?:-[\w-]+)?-width|border(?:-(?:block|inline)(?:-start|-end)?|-top|-right|-bottom|-left)?)\s*:", rule.Groups[1].Value);
        }
    }

    [Theory]
    [InlineData("", "2px solid CanvasText", "0")]
    [InlineData(@"\[aria-pressed=""true""\]", "4px double Highlight", "-4px")]
    public void DeckCardRows_ForcedColors_ShowFocusOutline(string pressedSelector, string outline, string offset)
    {
        var forcedColors = ReadMediaBlock(ReadWorkbenchCss(), @"@media\s*\(forced-colors:\s*active\)\s*\{");

        Assert.Matches($@"\.deck-card-button{pressedSelector}:focus-visible\s*\{{[^}}]*\boutline:\s*{outline};[^}}]*\boutline-offset:\s*{offset};", forcedColors);
    }

    [Fact]
    public void DeckCardMarkers_PhoneWidth_RenderAsSeparatePills()
    {
        var css = ReadWorkbenchCss();
        var phoneCss = ReadMediaBlock(css, @"@media\s*\(max-width:\s*767\.98px\)\s*\{");
        var marker = Regex.Match(phoneCss, @"\.deck-panel ::deep \.workbench-marker\s*\{([^}]*)\}");
        Assert.True(marker.Success, "Expected a phone-width deck card marker rule.");

        var declarations = marker.Groups[1].Value;
        Assert.Matches(@"\bdisplay:\s*inline-block\s*;", declarations);
        Assert.Matches(@"\bwhite-space:\s*nowrap\s*;", declarations);
        Assert.Matches(@"\bpadding-inline:\s*var\(--sp-2\)\s*;", declarations);
        Assert.Matches(@"\bborder:\s*1px solid var\(--studio-accent\)\s*;", declarations);
        Assert.Matches(@"\bborder-radius:\s*var\(--sp-3\)\s*;", declarations);
    }

    private static string ReadMediaBlock(string css, string pattern)
    {
        var media = Regex.Match(css, pattern);
        Assert.True(media.Success, $"Expected a media block matching {pattern}.");
        return ReadBlock(css, media.Index + media.Length - 1);
    }

    private static string ReadBlock(string source, int openingBrace)
    {
        var depth = 1;
        for (var index = openingBrace + 1; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}' && --depth == 0)
            {
                return source[(openingBrace + 1)..index];
            }
        }

        throw new InvalidOperationException("Expected a closing brace for the CSS block.");
    }

    [Fact]
    public void RunHeaderLayout_DesktopWidth_MetadataCannotCollapse()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        var desktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*768px\)\s*\{");
        var metadata = Regex.Match(desktopCss, @"(?m)^\s*\.run-meta\s*\{([^}]*)\}");
        var flex = Assert.Single(Regex.Matches(metadata.Groups[1].Value,
            @"(?:^|(?<=;))\s*(?:flex(?:-basis|-grow|-shrink)?|all)\s*:[^;]+"));
        Assert.Matches(@"^\s*flex-basis\s*:\s*100%\s*$", flex.Value);
    }

    [Fact]
    public void RunHeaderLayout_WideDesktop_DetailsOpenDoesNotReorderMetadata()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");
        var metadataOrder = Assert.Single(Regex.Matches(wideDesktopCss,
            @"(?m)^\s*(?<selector>[^{}]*\.run-meta\b[^{}]*)\{(?<declarations>[^}]*\border\s*:[^}]*)\}"));
        Assert.Equal(".run-meta", metadataOrder.Groups["selector"].Value.Trim());
        Assert.Matches(@"^\s*order\s*:\s*1\s*;\s*$", metadataOrder.Groups["declarations"].Value);
    }

    [Fact]
    public void RunHeaderLayout_WideDesktop_AnchorsOpenDetailsWithoutReflow()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");
        Assert.Matches(@"(?m)^\s*header\s*\{[^}]*\bposition:\s*relative;", wideDesktopCss);
        Assert.Matches(@"header details\[open\]\s*\{[^}]*\bflex-basis:\s*auto;[^}]*\bmax-height:\s*none;[^}]*\boverflow:\s*visible;", wideDesktopCss);
        Assert.Matches(@"\.run-details\s*\{[^}]*\bposition:\s*absolute;[^}]*\binset-block-start:\s*100%;", wideDesktopCss);
    }

    [Fact]
    public void RunHeaderLayout_WideDesktop_DetailsUseStrongerBorder()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");
        Assert.Matches(@"\.run-details\s*\{[^}]*\bborder:\s*1px solid var\(--studio-control-border\);", wideDesktopCss);
    }

    [Fact]
    public void RunHeaderLayout_WideDesktop_OpenDetailsUseOverlayShadow()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");
        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");

        Assert.Matches(@"\.run-details\s*\{[^}]*\bbox-shadow:\s*var\(--studio-shadow-overlay\);", wideDesktopCss);
    }

    [Fact]
    public void RunHeaderLayout_WideDesktop_UnbrokenTitleCanWrap()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");
        Assert.Matches(@"\.run-line h1\s*\{[^}]*\boverflow-wrap:\s*anywhere;", wideDesktopCss);
    }

    [Fact]
    public void RunHeaderLayout_ResponsiveWidths_RunLineCanWrap()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        foreach (Match media in Regex.Matches(css, @"@media\b[^{}]*\{"))
        {
            var mediaCss = ReadBlock(css, media.Index + media.Length - 1);
            Assert.DoesNotMatch(
                @"(?im)(?:^|,)\s*\.run-line\s*(?:,[^{}]+)?\{[^}]*\bflex-(?:wrap|flow)\s*:[^;}]*\bnowrap\b",
                mediaCss);
        }
    }

    [Fact]
    public void RunRootLine_LongPath_PreservesFullTitleAndText()
    {
        const string path = @"C:\Users\A Studio Owner\Documents\DeckFlow\Agent Workbench\Private runs\2026\December\A long folder name\Current run";
        var component = Render<AgentRunRootLine>(parameters => parameters.Add(line => line.RunRoot, path));

        var root = component.Find("code");
        Assert.Equal(path, root.GetAttribute("title"));
        Assert.Equal(path, root.TextContent);
    }

    [Fact]
    public void RunRootLine_PathWithPunctuation_IsIsolatedLeftToRight()
    {
        const string path = @"C:\Users\Studio Owner (Local)\Runs\";
        var component = Render<AgentRunRootLine>(parameters => parameters.Add(line => line.RunRoot, path));

        Assert.Equal(path, component.Find("code > bdi[dir='ltr']").TextContent);
    }

    [Fact]
    public void RunRootLine_WideDesktop_UsesOneLineWithStartEllipsis()
    {
        var css = ReadStudioCss("Shared", "Agent", "AgentRunRootLine.razor.css");

        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");
        Assert.Matches(@"(?m)^\s*p\s*\{[^}]*\bwhite-space:\s*nowrap;", wideDesktopCss);
        var pathRule = Regex.Match(wideDesktopCss, @"(?m)^\s*code\s*\{[^}]*\bdisplay:\s*inline-block;[^}]*\bmax-inline-size:\s*calc\(100%\s*-\s*([0-9]+(?:\.[0-9]+)?)em\);[^}]*\boverflow:\s*hidden;[^}]*\btext-overflow:\s*ellipsis;[^}]*\bdirection:\s*rtl;");
        Assert.True(pathRule.Success, "Expected the path rule with a reserve in em.");
        var reserve = double.Parse(pathRule.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(reserve >= 10, $"Expected a path reserve of at least 10em, found {pathRule.Groups[1].Value}em.");
    }

    [Fact]
    public void RunRootLine_WideDesktop_KeepsLabelAndPathInlineForCopying()
    {
        var css = ReadStudioCss("Shared", "Agent", "AgentRunRootLine.razor.css");
        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");

        Assert.DoesNotMatch(@"\bdisplay:\s*(?:inline-)?(?:flex|grid)\b", wideDesktopCss);
    }

    [Fact]
    public void RunLaunchLayout_WideDesktop_ReducesVerticalSpacing()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunLaunchBlock.razor.css");

        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");
        Assert.Matches(@"\.run-launch-block\s*\{\s*padding-block:\s*var\(--sp-2\);\s*\}", wideDesktopCss);
        Assert.Matches(@"\.run-launch-block\s*>\s*p,\s*\.run-launch-block\s*>\s*pre\s*\{\s*margin-block-end:\s*var\(--sp-2\);\s*\}",
            wideDesktopCss);
        Assert.Matches(@"\.run-launch-block\s*>\s*\.run-launch-waiting\s*\{\s*margin-block-end:\s*0;\s*\}",
            wideDesktopCss);
    }

    [Fact]
    public void RunLaunchLayout_WideDesktop_KeepsCommandOnUnwrappedScrollableLines()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunLaunchBlock.razor.css");
        var wideDesktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*1280px\)\s*\{");

        Assert.Matches(@"(?m)^\s*\.run-launch-block\s*>\s*pre\s*\{[^}]*\bwhite-space:\s*pre;[^}]*\boverflow-x:\s*scroll;[^}]*\bscrollbar-width:\s*thin;", wideDesktopCss);
    }

    [Fact]
    public void RunHeaderLayout_ActionsHint_HasBoundedWidth()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        var desktopCss = ReadMediaBlock(css, @"@media\s*\(min-width:\s*768px\)\s*\{");
        Assert.Matches(@"(?m)^\s*\.run-actions\s+::deep\s+\.disabled-control-hint\s*\{[^}]*\bmax-width:\s*\d+ch\s*;", desktopCss);
    }

    /// <summary>Checks that the budget entry rule keeps each counter on one line.</summary>
    [Fact]
    public void RunHeaderLayout_BudgetEntries_KeepNoWrap()
    {
        var css = ReadStudioCss("Shared", "Agent", "RunHeader.razor.css");

        var entry = Regex.Match(css, @"(?m)^\.budget-entry\s*\{([^}]*)\}");
        var wrapping = Assert.Single(Regex.Matches(entry.Groups[1].Value,
            @"(?:^|(?<=;))\s*(?:white-space|text-wrap(?:-mode)?|all)\s*:[^;]+", RegexOptions.IgnoreCase));
        Assert.Matches(@"^\s*white-space\s*:\s*nowrap\s*$", wrapping.Value);
    }

    [Fact]
    public void DeckCardName_Wraps_PrefersWordBoundaries()
    {
        var panelCss = ReadStudioCss("Shared", "Agent", "DeckPanel.razor.css");
        Assert.Matches(@"(?m)^\.deck-card-button\s*\{[^}]*\boverflow-wrap:\s*break-word;", panelCss);

        var css = ReadWorkbenchCss();
        Assert.Matches(@"\.deck-panel ::deep \.deck-card-row\s*\{[^}]*\bflex-wrap:\s*wrap;", css);
        Assert.Matches(@"\.deck-panel ::deep \.deck-card-button\s*\{[^}]*\bflex:\s*1 1 auto;[^}]*\bgrid-template-columns:\s*var\(--sp-6\) minmax\(0, 1fr\);", css);
    }

    [Fact]
    public void ManaCostLayout_InspectorAndDeckList_AlignToTheirRespectiveEdges()
    {
        var css = ReadStudioCss("Shared", "Agent", "ManaCost.razor.css");

        Assert.Matches(@"(?m)^\.card-inspector-values \.mana-cost\s*\{[^}]*\bjustify-content:\s*flex-start\s*;", css);
        Assert.Matches(@"(?m)^\.mana-cost\s*\{[^}]*\bjustify-content:\s*flex-end\s*;", css);
    }

    [Fact]
    public void ManaCostStyles_SymbolColors_PreserveWhiteAndForcedColors()
    {
        var css = ReadStudioCss("Shared", "Agent", "ManaCost.razor.css");
        Assert.Matches(@"(?m)^\.mana-symbol\s*\{[^}]*--mana-white:\s*#fff6d5\s*;", css);

        var forcedColors = ReadMediaBlock(css, @"@media\s*\(forced-colors:\s*active\)\s*\{");
        var symbol = Regex.Match(forcedColors, @"\.mana-symbol\s*\{([^}]*)\}");
        Assert.True(symbol.Success, "Expected the forced-colors mana symbol rule.");

        var declarations = symbol.Groups[1].Value;
        Assert.Matches(@"(?:^|;)\s*background:\s*Canvas\s*;", declarations);
        Assert.Matches(@"(?:^|;)\s*color:\s*CanvasText\s*;", declarations);
        Assert.Matches(@"(?:^|;)\s*border-color:\s*CanvasText\s*;", declarations);
    }

    /// <summary>Checks that disabled primary buttons use the shared muted styling.</summary>
    [Fact]
    public void DisabledPrimaryButtons_HaveNoAccentFill()
    {
        var css = StripCssCommentsAndStrings(ReadWorkbenchCss());
        var disabledPrimaryRules = Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")
            .Where(rule => Regex.IsMatch(rule.Groups[1].Value, @"\.btn-primary(?![\w-])")
                && Regex.IsMatch(rule.Groups[1].Value, @":disabled(?![\w-])"));

        foreach (var rule in disabledPrimaryRules)
        {
            Assert.DoesNotMatch(
                @"(?:^|;)\s*(?:color|background(?:-[\w-]+)?|border(?:-[\w-]+)?|--studio-button-(?:text|bg|border))\s*:[^;]*\bvar\(\s*--studio-(?:accent(?:-strong)?|on-accent)\s*[,)]",
                rule.Groups[2].Value);
        }

        var sharedRule = Assert.Single(disabledPrimaryRules,
            rule => Regex.IsMatch(rule.Groups[1].Value, @"\.btn-outline-secondary(?![\w-])"));
        var declarations = sharedRule.Groups[2].Value;
        Assert.Matches(@"(?:^|;)\s*background-color:\s*var\(--studio-surface-warm\)\s*;", declarations);
        Assert.Matches(@"(?:^|;)\s*color:\s*var\(--studio-muted\)\s*;", declarations);
        Assert.Matches(@"(?:^|;)\s*border-color:\s*var\(--studio-control-border\)\s*;", declarations);
    }

    /// <summary>Checks that the wizard's forward buttons receive the enabled accent fill.</summary>
    [Fact]
    public void WizardAdvanceButtons_AreFilledWhenEnabled()
    {
        var wizard = Render<RunSetupWizard>(parameters => parameters.Add(component => component.Draft, new AgentRunDraftState()));
        var continueButton = Assert.Single(wizard.FindAll("button"), button => button.TextContent.Trim() == "Continue");
        Assert.Contains("btn-primary", continueButton.ClassList);
        Assert.Contains("wizard-advance", continueButton.ClassList);

        var wizardSource = ReadStudioCss("Shared", "Agent", "RunSetupWizard.razor");
        var initializeButton = Regex.Match(wizardSource, """<button\b[^>]*\bclass="([^"]+)"[^>]*>\s*Initialize run\s*</button>""");
        Assert.True(initializeButton.Success, "Expected the Initialize run button.");
        var initializeClasses = Regex.Split(initializeButton.Groups[1].Value.Trim(), @"\s+");
        Assert.Contains("btn-primary", initializeClasses);
        Assert.Contains("wizard-advance", initializeClasses);

        var css = StripCssCommentsAndStrings(ReadWorkbenchCss());
        var advanceRule = Regex.Match(css, @"\.btn-primary\.wizard-advance(?![\w-])[^{}]*\{([^{}]*)\}");
        Assert.True(advanceRule.Success, "Expected the wizard advance button rule.");
        var declarations = advanceRule.Groups[1].Value;
        Assert.Matches(@"(?:^|;)\s*--studio-button-text:\s*var\(--studio-on-accent\)\s*;", declarations);
        Assert.Matches(@"(?:^|;)\s*--studio-button-bg:\s*var\(--studio-accent-strong\)\s*;", declarations);
        Assert.Matches(@"(?:^|;)\s*--studio-button-border:\s*var\(--studio-accent\)\s*;", declarations);
        Assert.Matches(@"(?:^|;)\s*--studio-button-hover-bg:\s*color-mix\(in srgb,\s*var\(--studio-accent-strong\)\s+90%,\s*var\(--studio-bg\)\)\s*;", declarations);
    }

    private static string ReadWorkbenchCss() =>
        ReadStudioCss("Pages", "AgentWorkbench.razor.css");

    internal static string ReadStudioCss(params string[] path) =>
        File.ReadAllText(Path.Combine([GetStudioDirectory(), .. path]));

    private static string GetStudioDirectory()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "DeckFlow.Studio")))
        {
            root = root.Parent;
        }

        var source = Assert.IsType<DirectoryInfo>(root);
        return Path.Combine(source.FullName, "DeckFlow.Studio");
    }

    [Fact]
    public void StudioScopedCss_CustomPropertyReferences_AreDefinedInStudio()
    {
        var studio = GetStudioDirectory();
        var css = Directory.EnumerateFiles(studio, "*.css", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(studio, path).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"))
            .ToDictionary(path => path, path => StripCssCommentsAndStrings(File.ReadAllText(path)));
        var defined = css.Values.SelectMany(FindCssCustomPropertyDefinitions).ToHashSet(StringComparer.Ordinal);

        foreach (var (path, source) in css.Where(file => file.Key.EndsWith(".razor.css", StringComparison.Ordinal)))
        {
            foreach (var property in FindCssCustomPropertiesWithoutFallback(source))
            {
                Assert.True(defined.Contains(property), $"{Path.GetRelativePath(studio, path)} references undefined property {property}.");
            }
        }
    }

    [Fact]
    public void StudioScopedCss_CustomPropertySyntax_DistinguishesDeclarationsAndFallbacks()
    {
        var css = StripCssCommentsAndStrings("""
            .btn--panel:hover {
                /* --commented: red; color: var(--commented-reference); */
                --defined: red;
                color: var(--defined);
                background: var(--optional, red);
                border-color: var(--nested, var(--required));
            }
            """);

        Assert.Equal(new[] { "--defined" }, FindCssCustomPropertyDefinitions(css));
        Assert.Equal(new[] { "--defined", "--required" }, FindCssCustomPropertiesWithoutFallback(css));
    }

    private static string StripCssCommentsAndStrings(string css) =>
        Regex.Replace(css, """/\*.*?\*/|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'""",
            match => match.Value.StartsWith("/*", StringComparison.Ordinal) ? " " : "\"\"", RegexOptions.Singleline);

    private static IEnumerable<string> FindCssCustomPropertyDefinitions(string css) =>
        Regex.Matches(css, @"(?:\{|;)\s*(--[\w-]+)\s*:")
            .Select(match => match.Groups[1].Value);

    private static IEnumerable<string> FindCssCustomPropertiesWithoutFallback(string css) =>
        Regex.Matches(css, @"var\(\s*(--[\w-]+)\s*\)")
            .Select(match => match.Groups[1].Value);

    private static void AssertDisplayText<T>(Func<T, string> format) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
        {
            var label = format(value);
            Assert.False(string.IsNullOrWhiteSpace(label));
            if (System.Text.RegularExpressions.Regex.IsMatch(value.ToString(), "[a-z][A-Z]"))
            {
                Assert.NotEqual(value.ToString(), label);
            }
        }
    }

    private static void AssertFormClasses<T>(IRenderedComponent<T> component) where T : IComponent
    {
        var controls = component.FindAll("input, select, textarea");
        Assert.NotEmpty(controls);
        Assert.All(controls, control => Assert.Contains(
            control.LocalName == "select" ? "form-select" :
            control.GetAttribute("type") == "checkbox" ? "form-check-input" : "form-control",
            control.ClassList));
    }
}
