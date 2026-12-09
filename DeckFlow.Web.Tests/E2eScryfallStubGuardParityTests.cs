using System.Text.RegularExpressions;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Scryfall.E2eStub;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class E2eScryfallStubGuardParityTests
{
    [Fact]
    public void OutageSentinelPrefix_E2eGuard_MatchesStubHandler()
    {
        var guard = File.ReadAllText(Path.Combine(RepoPaths.Root(), "DeckFlow.Web/e2e/support/scryfall-stub-guard.ts"));
        var prefix = Regex.Match(guard, @"outageSentinelPrefix\s*=\s*'([^']*)'").Groups[1].Value;
        Assert.NotEmpty(prefix);
        Assert.Equal(E2eScryfallStubHandler.OutageSentinelPrefix, prefix);
    }

    [Fact]
    public void StubPageAttribute_E2eGuard_MatchesDeckModulesView()
    {
        var guard = File.ReadAllText(Path.Combine(RepoPaths.Root(), "DeckFlow.Web/e2e/support/scryfall-stub-guard.ts"));
        var attribute = Regex.Match(guard, @"scryfallStubPageAttribute\s*=\s*'([^']*)'").Groups[1].Value;
        var activeValue = Regex.Match(guard, @"scryfallStubActiveValue\s*=\s*'([^']*)'").Groups[1].Value;
        Assert.NotEmpty(attribute);
        Assert.NotEmpty(activeValue);

        var view = File.ReadAllText(Path.Combine(RepoPaths.Root(), "DeckFlow.Web/Views/Deck/DeckModules.cshtml"));
        Assert.Contains(attribute + "=\"", view);
        Assert.Contains("\"" + activeValue + "\"", view);
    }

    [Fact]
    public void StubEnvironmentVariable_PlaywrightConfig_MatchesServerConstant()
    {
        var config = File.ReadAllText(Path.Combine(RepoPaths.Root(), "DeckFlow.Web/playwright.config.ts"));
        Assert.Contains("'" + E2eScryfallStubServiceCollectionExtensions.StubEnvironmentVariable + "'", config);
    }
}
