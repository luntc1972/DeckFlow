using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class DeckModulesLayoutCssTests
{
    [Fact]
    public void DeckModulesHybridLayout_DefinesTopLevelRegions()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex(@"\.deck-modules__commander\s*\{[^}]*display:\s*flex;[^}]*flex-wrap:\s*wrap;", RegexOptions.Singleline), content);
        Assert.Matches(new Regex(@"\.deck-modules__overview\s*\{", RegexOptions.Singleline), content);
        Assert.Matches(new Regex(@"\.deck-modules__unassigned\s*\{", RegexOptions.Singleline), content);
        AssertFullWidthRegions(content);
    }

    [Fact]
    public void FullWidthRegions_ReorderedSelectorsPassButMissingRequirementsFail()
    {
        const string unrelatedRule = "@media (min-width: 1px) { .unrelated { grid-column: 1 / -1; } }";
        string[] selectors =
        [
            ".deck-modules__report",
            ".deck-modules__unassigned",
            ".deck-modules__configuration",
            ".deck-modules__empty",
            ".deck-modules__howto",
        ];
        const string declaration = " { grid-column: 1 / -1; }";

        AssertFullWidthRegions(unrelatedRule + string.Join(", ", selectors) + declaration);
        foreach (var missingSelector in selectors)
        {
            var incompleteRule = string.Join(", ", selectors.Where(selector => selector != missingSelector)) + declaration;
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertFullWidthRegions(unrelatedRule + incompleteRule));
        }

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertFullWidthRegions(unrelatedRule + string.Join(", ", selectors) + " { color: red; }"));
    }

    private static void AssertFullWidthRegions(string content)
    {
        var uncommentedContent = Regex.Replace(content, @"/\*[\s\S]*?\*/", string.Empty);
        var fullWidthRule = Regex.Matches(uncommentedContent,
                @"(?:\A|(?<=[{}]))\s*(?<selectors>[^{};@]+)\{(?<declarations>[^{}]*)\}", RegexOptions.Singleline)
            .Cast<Match>()
            .FirstOrDefault(match => match.Groups["selectors"].Value
                .Split(',', StringSplitOptions.TrimEntries).Contains(".deck-modules__howto", StringComparer.Ordinal));

        Assert.NotNull(fullWidthRule);
        Assert.Matches(@"(?:\A|;)\s*grid-column:\s*1\s*/\s*-1\s*;", fullWidthRule.Groups["declarations"].Value);
        var ruleSelectors = fullWidthRule.Groups["selectors"].Value.Split(',', StringSplitOptions.TrimEntries);
        foreach (var selector in new[]
        {
            ".deck-modules__howto",
            ".deck-modules__empty",
            ".deck-modules__configuration",
            ".deck-modules__unassigned",
            ".deck-modules__report",
        })
        {
            Assert.Contains(selector, ruleSelectors);
        }
    }

    [Fact]
    public void DeckModulesConfiguration_UsesFourColumnDesktopGrid()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex(@"@media \(min-width: 1024px\)\s*\{[^@]*\.deck-modules__configuration\s*\{[^}]*grid-template-columns:\s*minmax\(0, 1fr\) minmax\(0, 1fr\) minmax\(0, 2fr\) auto;", RegexOptions.Singleline), content);
    }

    [Fact]
    public void DeckModulesWorkspace_PlacesCoreBeforeActiveAlternativeAtDesktop()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex(@"\.deck-modules__workspace\s*\{[^}]*grid-column:\s*1 / -1", RegexOptions.Singleline), content);
        Assert.Matches(new Regex(@"@media \(min-width: 1024px\)\s*\{[^@]*\.deck-modules__workspace\s*\{[^}]*display:\s*grid;[^}]*grid-template-columns:\s*minmax\(0, 1fr\) minmax\(0, 2fr\)", RegexOptions.Singleline), content);
    }

    [Fact]
    public void DeckModulesDesktopLayout_FlattensUnassignedAndAlignsConfiguration()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex(@"\.deck-modules__unassigned \.deck-modules__assignment\s*\{[^}]*padding:\s*0;[^}]*border:\s*0;[^}]*background:\s*transparent;", RegexOptions.Singleline), content);
        Assert.Matches(new Regex(@"@media \(min-width: 1024px\)\s*\{[^@]*\.deck-modules__configuration\s*\{[^}]*align-items:\s*start;", RegexOptions.Singleline), content);
    }

    [Fact]
    public void DeckModulesActions_StyleSecondaryActionsSeparately()
    {
        string content = ReadSiteCommonCss();

        Assert.Matches(new Regex(@"\.deck-modules__actions \[data-deck-modules-analyze\],\s*\.deck-modules__actions \[data-deck-modules-export\],\s*\.deck-modules__actions \[data-deck-modules-copy\]\s*\{[^}]*border:", RegexOptions.Singleline), content);
    }

    [Fact]
    public void DeckModulesMoveButtons_UseInkLabelOnDesktop()
    {
        var content = Regex.Replace(ReadSiteCommonCss(), @"/\*[\s\S]*?\*/", string.Empty);
        var mediaRule = Assert.Single(Regex.Matches(content, @"@media\s*\(min-width:\s*761px\)\s*\{").Cast<Match>());
        var body = ReadBlockBody(content, mediaRule.Index + mediaRule.Length - 1);
        var moveRule = Assert.Single(Regex.Matches(body,
                @"(?:\A|(?<=[{}]))\s*(?<selectors>[^{};@]+)\{(?<declarations>[^{}]*)\}", RegexOptions.Singleline)
            .Cast<Match>(),
            rule => rule.Groups["selectors"].Value.Split(',', StringSplitOptions.TrimEntries).Any(selector =>
                selector is ".deck-modules__assignment > button[data-deck-modules-move]"
                    or ".deck-modules__move-bar > button[data-deck-modules-move]"));

        var declarations = moveRule.Groups["declarations"].Value;
        Assert.True(Regex.IsMatch(declarations, @"(?:\A|;)\s*background:\s*var\(--panel\)\s*(?:;|\z)"),
            "desktop Move rule lacks background: var(--panel)");
        Assert.True(Regex.IsMatch(declarations, @"(?:\A|;)\s*color:\s*var\(--ink\)\s*(?:;|\z)"),
            "desktop Move rule lacks color: var(--ink)");
    }

    private static string ReadBlockBody(string content, int openingBrace)
    {
        var depth = 1;
        for (var index = openingBrace + 1; index < content.Length; index++)
        {
            if (content[index] == '{')
            {
                depth++;
            }
            else if (content[index] == '}' && --depth == 0)
            {
                return content[(openingBrace + 1)..index];
            }
        }

        throw new InvalidOperationException("Missing closing brace for CSS block.");
    }

    private static string ReadSiteCommonCss()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "DeckFlow.Web", "wwwroot", "css", "site-common.css"));
}
