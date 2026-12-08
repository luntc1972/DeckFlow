using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Pins the shared report panels, semantic rails and overflow behavior.
/// </summary>
public sealed class DeckModulesReportCssTests
{
    private static readonly Lazy<string> SiteCommonCss = new(() => File.ReadAllText(
        Path.Combine(RepoPaths.Root(), "DeckFlow.Web", "wwwroot", "css", "site-common.css")));

    [Fact]
    public void ReportRails_AreComponentScopedPropertiesWithFallbacks()
    {
        var rule = Regex.Match(DeckModulesBlock(), @"\.deck-modules__report\s*\{[^}]*--deck-modules-finding-rail:[^}]*\}", RegexOptions.Singleline);
        Assert.True(rule.Success);
        Assert.Contains("--deck-modules-finding-rail: var(--danger, #c53030)", rule.Value);
        Assert.Contains("--deck-modules-notice-rail: var(--muted)", rule.Value);
        Assert.Contains("--deck-modules-success-rail: var(--success, #2f855a)", rule.Value);

        var supports = Regex.Match(DeckModulesBlock(), @"@supports\s*\(color: color-mix\(in srgb, red, blue\)\)\s*\{\s*\.deck-modules__report\s*\{([^}]+)\}", RegexOptions.Singleline);
        Assert.True(supports.Success);
        Assert.Contains("--deck-modules-finding-rail: color-mix(in srgb, var(--danger, #c53030) 60%, var(--ink))", supports.Groups[1].Value);
        Assert.Contains("--deck-modules-success-rail: color-mix(in srgb, var(--success, #2f855a) 60%, var(--ink))", supports.Groups[1].Value);
    }

    [Fact]
    public void DiagnosticGroups_UsePanelBackgroundAndFourPixelInlineStartRail()
    {
        var block = DeckModulesBlock();
        var rule = Regex.Match(block, @"\.deck-modules__diagnostic-group\s*,\s*\.deck-modules__verified\s*\{([^}]+)\}", RegexOptions.Singleline);
        Assert.True(rule.Success);
        Assert.Contains("border-inline-start: 4px solid var(--deck-modules-notice-rail)", rule.Value);
        Assert.Contains("background: var(--panel)", rule.Value);
        Assert.Matches(@"(?s)\.deck-modules__diagnostic-group--finding\s*\{[^}]*border-inline-start-color:\s*var\(--deck-modules-finding-rail\)", block);
        Assert.Matches(@"(?s)\.deck-modules__verified\s*\{[^}]*border-inline-start-color:\s*var\(--deck-modules-success-rail\)", block);
    }

    [Fact]
    public void VerifiedPanel_DeclaresNoDisplay()
    {
        Assert.DoesNotMatch(@"\bdisplay\s*:", RuleBody(".deck-modules__verified", includeDescendants: true));
    }

    [Fact]
    public void OverflowList_IsCappedAtSixteenRemAndScrolls()
    {
        var rule = RuleBody(".deck-modules__diagnostic-group details ul");
        Assert.Contains("max-block-size: 16rem", rule);
        Assert.Contains("overflow: auto", rule);
    }

    [Fact]
    public void DeckModulesBlock_HasNoThemeSurfaceAndNoBareSuccessOrDanger()
    {
        var block = DeckModulesBlock();
        Assert.DoesNotContain("--theme-surface", block);
        Assert.DoesNotContain("var(--success)", block);
        Assert.DoesNotContain("var(--danger)", block);
    }

    [Fact]
    public void CompileButtonSpinner_UsesInlineFlexOnlyWhileSpinnerPresent()
    {
        var block = DeckModulesBlock();
        Assert.Matches(@"(?s)\.deck-modules \[data-deck-modules-compile\]:has\(> \.cutlab-busy-spinner\)\s*\{[^}]*display:\s*inline-flex", block);
        Assert.DoesNotMatch(@"(?s)(?:^|})\s*\.deck-modules \[data-deck-modules-compile\]\s*\{[^}]*display\s*:", block);
    }

    [Fact]
    public void BusySpinnerKeyframes_AreDefinedOnce()
    {
        Assert.Single(Regex.Matches(SiteCommonCss.Value, @"@keyframes\s+busy-spin\b"));
    }

    private static string DeckModulesBlock()
    {
        var block = Regex.Match(SiteCommonCss.Value, @"/\* Deck Modules: shared responsive layout for all guild themes\. \*/.*?/\* end Phase 3: deck-modules analysis \*/", RegexOptions.Singleline);
        Assert.True(block.Success, "Deck Modules CSS block was not found.");
        return block.Value;
    }

    private static string RuleBody(string selector, bool includeDescendants = false)
    {
        var rules = Regex.Matches(DeckModulesBlock(), @"([^{}]+)\{([^{}]*)\}", RegexOptions.Singleline)
            .Cast<Match>()
            .Where(rule => includeDescendants
                ? rule.Groups[1].Value.Contains(selector, StringComparison.Ordinal)
                : rule.Groups[1].Value.Split(',').Any(part => part.Trim() == selector))
            .ToArray();
        Assert.NotEmpty(rules);
        return string.Join("\n", rules.Select(rule => rule.Groups[2].Value));
    }
}
