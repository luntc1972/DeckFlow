using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class BracketCardNameListTests
{
    [Fact]
    public void Join_PreservesCommasWithinNames()
    {
        Assert.Equal("Braids, Cabal Minion; Mana Crypt",
            BracketCardNameList.Join(["Braids, Cabal Minion", "Mana Crypt"]));
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Prompt_GameChangerViolationList_UsesSemicolonSeparator(string platformName)
    {
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;
        var assessment = new CommanderEvaluator(ruleset).Evaluate(
            ["Braids, Cabal Minion", "Demonic Tutor"], CommanderComboEvidence.CheckedNone, targetTier: 2);
        var prompt = new BracketPromptVariantRegistry([
            new ChatGptBracketPromptVariant(),
            new ClaudeBracketPromptVariant(),
            new GeminiBracketPromptVariant(),
        ]).Build(AiPlatform.Normalize(platformName), assessment, "Game Changer separator deck", ruleset);

        Assert.Contains("2 Game Changers: Braids, Cabal Minion; Demonic Tutor", prompt,
            StringComparison.Ordinal);
    }
}
