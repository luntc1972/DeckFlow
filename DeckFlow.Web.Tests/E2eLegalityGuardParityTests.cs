using System.Text.RegularExpressions;
using DeckFlow.Web.Extensions;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class E2eLegalityGuardParityTests
{
    [Fact]
    public void LookupOffSpellings_E2eGuard_MatchesServerOffSpellings()
    {
        var guard = File.ReadAllText(Path.Combine(RepositoryRoot, "DeckFlow.Web/e2e/support/legality-lookup-guard.ts"));
        var match = Regex.Match(guard, @"lookupOffSpellings\s*=\s*\[(?<values>[^\]]*)\]");
        var spellings = Regex.Matches(match.Groups["values"].Value, "'([^']+)'")
            .Select(value => value.Groups[1].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(spellings);
        Assert.True(spellings.SetEquals(DeckModulesLegalityServiceCollectionExtensions.OffSpellings));
    }

    [Fact]
    public void PageLookupAttribute_E2eGuard_MatchesDeckModulesView()
    {
        var guard = File.ReadAllText(Path.Combine(RepositoryRoot, "DeckFlow.Web/e2e/support/legality-lookup-guard.ts"));
        var attribute = Regex.Match(guard, @"legalityLookupPageAttribute\s*=\s*'([^']*)'").Groups[1].Value;
        Assert.NotEmpty(attribute);
        var view = File.ReadAllText(Path.Combine(RepositoryRoot, "DeckFlow.Web/Views/Deck/DeckModules.cshtml"));
        Assert.Contains(attribute + "=\"", view);
    }

    private static string RepositoryRoot
    {
        get
        {
            var directory = AppContext.BaseDirectory;
            while (!Directory.Exists(Path.Combine(directory, "DeckFlow.Web")))
            {
                directory = Directory.GetParent(directory)?.FullName
                    ?? throw new DirectoryNotFoundException("Could not locate DeckFlow.Web.");
            }

            return directory;
        }
    }
}
