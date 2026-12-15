using System.Text.Json;
using DeckFlow.Core.Commander;
using Xunit;

namespace DeckFlow.Web.Tests.Bracket;

/// <summary>Checks parity while the Core resource and Web bracket data coexist.</summary>
public sealed class CommanderRulesetParityTests
{
    /// <summary>Deleted in Phase 2 together with bracket-data.json.</summary>
    [Fact]
    public void LoadEmbedded_WebBracketData_MatchesAllThreeCardLists()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "DeckFlow.Web", "Data", "bracket-data.json"));
        using var stream = File.OpenRead(path);
        using var webData = JsonDocument.Parse(stream);
        var ruleset = CommanderRuleset.LoadEmbedded();
        var differences = new List<string>();

        Compare("gameChangers", ruleset.GameChangers.Select(card => card.Name));
        Compare("massLandDenialCards", ruleset.MassLandDenialCards);
        Compare("extraTurnCards", ruleset.ExtraTurnCards);

        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));

        void Compare(string propertyName, IEnumerable<string> rulesetNames)
        {
            var web = webData.RootElement.GetProperty(propertyName).EnumerateArray()
                .Select(element => element.GetString()!)
                .ToLookup(ruleset.NormalizeCardName, StringComparer.Ordinal);
            var core = rulesetNames.ToLookup(ruleset.NormalizeCardName, StringComparer.Ordinal);

            var onlyInWeb = web.Where(group => !core.Contains(group.Key)).SelectMany(group => group)
                .Order(StringComparer.Ordinal).ToArray();
            var onlyInCore = core.Where(group => !web.Contains(group.Key)).SelectMany(group => group)
                .Order(StringComparer.Ordinal).ToArray();

            if (onlyInWeb.Length > 0 || onlyInCore.Length > 0)
            {
                differences.Add($"{propertyName} differs. Only in bracket-data.json [{string.Join(", ", onlyInWeb)}]. "
                    + $"Only in the Core ruleset [{string.Join(", ", onlyInCore)}].");
            }
        }
    }
}
