using Xunit;

namespace DeckFlow.Web.Tests;

internal static class CommanderPromptContractAssertions
{
    internal static void AssertNoCedh(string prompt) =>
        Assert.DoesNotContain("cEDH", prompt, StringComparison.OrdinalIgnoreCase);

    public static void AssertCurrentWording(string prompt, string platform)
    {
        string[] stalePhrases =
        [
            "single most important",
            "driven primarily",
            "winning line by about turn",
            "above any other factor",
            "re-confirm",
            "October 2025"
        ];

        Assert.All(stalePhrases, phrase => Assert.DoesNotContain(phrase, prompt, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotMatch(@"(?i)below\s+\d", prompt);
        Assert.DoesNotMatch(@"(?i)\bBracket\s+(?:2\s*[:(]?\s*Core|3\s*[:(]?\s*Upgraded|4\s*[:(]?\s*Optimized|5\s*[:(]?\s*cEDH)\b", prompt);

        if (platform == "Gemini")
        {
            Assert.DoesNotContain("deep cEDH metagame knowledge", prompt, StringComparison.OrdinalIgnoreCase);
        }
    }
}
