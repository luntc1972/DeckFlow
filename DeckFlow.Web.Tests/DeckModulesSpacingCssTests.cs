using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class DeckModulesSpacingCssTests
{
    [Fact]
    public void DeckModulesSpacing_UsesCompactFlowAndActionBar()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex("\\.deck-modules\\s*\\{[^}]*row-gap:\\s*0;[^}]*column-gap:\\s*0\\.75rem", RegexOptions.Singleline), content);
        Assert.Matches(new Regex("\\.deck-modules > :not\\(:empty\\)\\s*\\{[^}]*margin-block-end:\\s*0\\.75rem", RegexOptions.Singleline), content);
        Assert.Matches(new Regex("\\.deck-modules__actions\\s*\\{[^}]*display:\\s*flex[^}]*flex-wrap:\\s*wrap[^}]*gap:\\s*0\\.5rem[^}]*grid-column:\\s*1 / -1", RegexOptions.Singleline), content);
    }

    [Fact]
    public void DeckModulesEmptyStatusSlots_KeepZeroFlowWithoutDisplayNone()
    {
        string content = ReadSiteCommonCss();

        var emptySlot = new Regex(@"(?m)^\s*\.deck-modules__feedback > :empty\s*\{(?=[^}]*min-block-size:\s*0;)(?=[^}]*margin:\s*0;)(?=[^}]*padding:\s*0;)");
        Assert.True(emptySlot.IsMatch(content), "RED DeckModulesEmptyStatusSlots_KeepZeroFlowWithoutDisplayNone");
        Assert.DoesNotMatch(@"\.deck-modules__feedback\b[^{}]*:empty[^{}]*\{[^}]*display\s*:\s*none\b", content);
    }

    [Fact]
    public void ConfigurationTextarea_DefaultSize_IsAtMostFiveRem()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex(@"\.deck-modules \.deck-modules__configuration \.deck-modules__field > textarea\s*\{[^}]*min-height:\s*0;[^}]*height:\s*5rem;", RegexOptions.Singleline), content);
    }

    [Fact]
    public void ConfigurationHeadingAndSummaries_Margins_AreZero()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex(@"\.deck-modules__configuration > h2,\s*\.deck-modules__configuration-summaries p\s*\{[^}]*margin:\s*0;", RegexOptions.Singleline), content);
    }

    [Fact]
    public void EmptyStatusSlots_DoNotUseNegativeMarginOrGridRowGap()
    {
        string content = ReadSiteCommonCss();

        Match feedbackRule = Regex.Match(content, @"(?m)^\s*\.deck-modules__feedback > :empty\s*\{([^}]*)\}");
        Assert.True(feedbackRule.Success, "RED EmptyStatusSlots_DoNotUseNegativeMarginOrGridRowGap");
        Assert.DoesNotContain("margin-block-end", feedbackRule.Groups[1].Value);
        Assert.DoesNotMatch(@"(?:display:\s*none|visibility:\s*hidden)", feedbackRule.Groups[1].Value);

        foreach (string slot in new[] { "reconciliation" })
        {
            Match rule = Regex.Match(content, @"\.deck-modules > \[data-deck-modules-" + slot + @"\]:empty[^{}]*\{([^}]*)\}");
            Assert.True(rule.Success);
            Assert.DoesNotContain("margin-block-end", rule.Groups[1].Value);
            Assert.DoesNotMatch(@"(?:display:\s*none|visibility:\s*hidden)", rule.Groups[1].Value);
        }

        Assert.Matches(@"\.deck-modules\s*\{[^}]*row-gap:\s*0;[^}]*column-gap:\s*0\.75rem;", content);
        Assert.Matches(@"@media \(max-width: 760px\)\s*\{\s*\.deck-modules\s*\{[^}]*row-gap:\s*0;[^}]*column-gap:\s*0\.8rem;", content);
    }

    [Fact]
    public void DeckModulesFeedbackZones_AreFullWidthAndCollapseWhenEmpty()
    {
        string content = ReadSiteCommonCss();

        var feedbackMargin = new Regex(@"(?m)^\s*\.deck-modules > \.deck-modules__feedback\s*\{[^}]*margin-block-end:\s*0;");
        Assert.True(feedbackMargin.IsMatch(content), "RED DeckModulesFeedbackZones_AreFullWidthAndCollapseWhenEmpty");
        Assert.Matches(@"(?m)^\s*(?=[^{}]*\.deck-modules > \.deck-modules__feedback\s*[,\{])(?=[^{}]*\.deck-modules > \[data-deck-modules-banners\]\s*[,\{])[^{}]+\{[^}]*grid-column:\s*1 / -1;", content);

        const string emptyZone = @"(?m)^\s*\.deck-modules__feedback:not\(:has\(> :not\(:empty\)\)\)\s*\{";
        Assert.Matches(emptyZone + @"(?=[^}]*position:\s*absolute;)(?=[^}]*clip:\s*[^;}]+;)", content);
        Assert.DoesNotMatch(emptyZone + @"[^}]*display\s*:\s*none\b", content);
    }

    private static string ReadSiteCommonCss()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "DeckFlow.Web", "wwwroot", "css", "site-common.css"));
}
