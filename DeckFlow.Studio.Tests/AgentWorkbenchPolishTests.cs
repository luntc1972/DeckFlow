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

        var phoneCss = ReadBlock(css, media.Index + media.Length - 1);
        Assert.Matches(@"\.workspace\s*\{[^}]*\bflex:\s*0 0 auto\s*;", phoneCss);
        Assert.Matches(@"\.workspace-panel\s*\{[^}]*\boverflow:\s*visible\s*;", phoneCss);
        Assert.Matches(@"(?m)^\.workspace\s*\{[^}]*\bflex:\s*1 0 320px\s*;", css[..media.Index]);

        static string ReadBlock(string source, int openingBrace)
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

            throw new InvalidOperationException("Expected a closing brace for the phone-width media block.");
        }
    }

    private static string ReadWorkbenchCss()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "DeckFlow.Studio")))
        {
            root = root.Parent;
        }

        var source = Assert.IsType<DirectoryInfo>(root);
        return File.ReadAllText(Path.Combine(source.FullName, "DeckFlow.Studio", "Pages", "AgentWorkbench.razor.css"));
    }

    [Fact]
    public void StudioScopedCss_CustomPropertyReferences_AreDefinedInStudio()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "DeckFlow.Studio")))
        {
            root = root.Parent;
        }

        var studio = Path.Combine(Assert.IsType<DirectoryInfo>(root).FullName, "DeckFlow.Studio");
        var css = Directory.EnumerateFiles(studio, "*.css", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(studio, path).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"))
            .ToDictionary(path => path, File.ReadAllText);
        var defined = css.Values.SelectMany(source => Regex.Matches(source, @"(--[\w-]+)\s*:"))
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var (path, source) in css.Where(file => file.Key.EndsWith(".razor.css", StringComparison.Ordinal)))
        {
            foreach (Match reference in Regex.Matches(source, @"var\(\s*(--[\w-]+)"))
            {
                var property = reference.Groups[1].Value;
                Assert.True(defined.Contains(property), $"{Path.GetRelativePath(studio, path)} references undefined property {property}.");
            }
        }
    }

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
