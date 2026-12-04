using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Guards Deck Modules' mobile treatment without changing desktop styling.
/// </summary>
public sealed class DeckModulesMobileLayoutCssTests
{
    [Fact]
    public void SyncColumns_TrackDoesNotExceedContainer()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(
            new Regex(
                "\\.sync-columns\\s*\\{[^}]*grid-template-columns:\\s*repeat\\(auto-fit,\\s*minmax\\(min\\(280px,\\s*100%\\),\\s*1fr\\)\\)",
                RegexOptions.Singleline),
            content);
    }

    [Fact]
    public void DeckModulesMobileLayout_IsScopedToDeckModulesAtMobileBreakpoint()
    {
        string content = ReadSiteMobileCss();

        Assert.Matches(
            new Regex(
                "@media\\s*\\(max-width:\\s*900px\\)[^{]*\\{(?:(?!@media).)*\\.deck-modules",
                RegexOptions.Singleline),
            content);
    }

    [Fact]
    public void PromptDownloadButton_AllowsLongLabelsToWrapOnMobile()
    {
        string content = ReadSiteMobileCss();

        Assert.Matches(
            new Regex(
                "@media\\s*\\(max-width:\\s*600px\\)[^{]*\\{(?:(?!@media).)*?\\.prompt-sticky-download__button\\s*\\{[^}]*white-space:\\s*normal;[^}]*max-width:\\s*100%",
                RegexOptions.Singleline),
            content);
    }

    [Fact]
    public void DeckModulesMobileLayout_ProvidesFortyFourPixelTouchTargets()
    {
        string content = ReadSiteMobileCss();

        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+\\.run-button[^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+\\.copy-button[^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+button\\[data-deck-modules-move\\][^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+select\\[data-df-select\\][^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+input:not\\(\\[type=checkbox\\]\\)[^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+textarea[^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+\\.df-select__trigger[^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+\\[data-deck-modules-alternative\\][^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
    }

    [Fact]
    public void DeckModulesMobileLayout_ProvidesAssignmentCheckboxHitArea()
    {
        string content = ReadSiteMobileCss();

        Assert.Matches(
            new Regex(
                "\\.deck-modules\\s+\\.deck-modules__assignment\\s+input\\[type=checkbox\\]\\[data-deck-modules-select\\][^{}]*\\{[^}]*min-height:\\s*44px",
                RegexOptions.Singleline),
            content);
    }

    [Fact]
    public void DeckModulesMobileLayout_ContainsResponsivePathsAssignmentsAndTextareas()
    {
        string content = ReadSiteMobileCss();

        Assert.Matches(
            new Regex(
                "@media\\s*\\(max-width:\\s*900px\\)[^{]*\\{(?:(?!@media).)*\\.deck-modules\\s+textarea[^{}]*\\{[^}]*max-width:\\s*100%[^}]*overflow-x:\\s*auto",
                RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex(
                "@media\\s*\\(max-width:\\s*900px\\)[^{]*\\{(?:(?!@media).)*\\.deck-modules\\s+\\.deck-modules__path,\\s+\\.deck-modules\\s+\\.deck-modules__path-header[^{}]*\\{[^}]*grid-template-columns:\\s*minmax\\(0,\\s*1fr\\)",
                RegexOptions.Singleline),
            content);
        Assert.False(
            content.Contains("deck-modules__assignment > button[data-deck-modules-move]", StringComparison.Ordinal),
            "removed selector still in site-mobile.css: deck-modules__assignment > button[data-deck-modules-move]");

        string commonCss = ReadSiteCommonCss();
        Match phoneMedia = Regex.Match(
            commonCss,
            @"@media\s*\(max-width:\s*760px\)\s*\{(?<body>(?:[^{}]+|(?<depth>\{)|(?<-depth>\}))*)(?(depth)(?!))\}");
        Assert.True(phoneMedia.Success, "site-common.css must define a max-width: 760px media block");
        string phoneCss = phoneMedia.Groups["body"].Value;
        Assert.Matches(
            @"\.deck-modules__move-bar\s*\{(?=\s*(?:[^}]*;\s*)?position:\s*sticky\s*(?:;|\}))(?=\s*(?:[^}]*;\s*)?inset-block-end:\s*0\s*(?:;|\}))[^}]*\}",
            phoneCss);

        foreach (Match pathRule in Regex.Matches(phoneCss, @"\.deck-modules__path\s*\{([^}]*)\}"))
        {
            foreach (Match overflow in Regex.Matches(pathRule.Groups[1].Value, @"(?:^|;)\s*overflow:\s*([^;}]+)"))
            {
                Assert.Contains(overflow.Groups[1].Value.Trim(), new[] { "clip", "visible" });
            }
        }
    }

    [Fact]
    public void HubDecorativeChevrons_HaveEmptyAccessibleNames()
    {
        string content = ReadSiteMobileCss();

        Assert.Matches(
            new Regex("\\.hub-card::after\\s*\\{[^}]*content:\\s*\\\"›\\\" / \\\"\\\";", RegexOptions.Singleline),
            content);
        Assert.Matches(
            new Regex("\\.hub-hero--primary::after\\s*\\{[^}]*content:\\s*\\\"›\\\" / \\\"\\\";", RegexOptions.Singleline),
            content);
    }

    [Fact]
    public void SiteCommonCss_DoesNotContainRemovedSelectors()
    {
        string content = ReadSiteCommonCss();

        Assert.DoesNotContain("feedback-submit--busy", content, StringComparison.Ordinal);
        Assert.DoesNotContain("manabase-analysis-tabs--single", content, StringComparison.Ordinal);
        Assert.DoesNotContain("analysis-workbench-grid__output", content, StringComparison.Ordinal);
        Assert.False(
            content.Contains("button[data-deck-modules-move]:nth-last-child", StringComparison.Ordinal),
            "removed selector still in site-common.css: button[data-deck-modules-move]:nth-last-child");
    }

    private static string ReadSiteMobileCss()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "DeckFlow.Web",
            "wwwroot",
            "css",
            "site-mobile.css"));

    private static string ReadSiteCommonCss()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "DeckFlow.Web",
            "wwwroot",
            "css",
            "site-common.css"));
}
