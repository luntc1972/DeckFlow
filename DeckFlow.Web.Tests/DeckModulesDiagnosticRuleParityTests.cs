using System.Text.RegularExpressions;
using DeckFlow.Core.Modular;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Ensures D-14 gives every server diagnostic rule exactly one client entry.
/// </summary>
public sealed class DeckModulesDiagnosticRuleParityTests
{
    [Fact]
    public void ClientDiagnosticRules_CoverEveryServerRule()
    {
        var source = File.ReadAllText(Path.Combine(RepoPaths.Root(), "DeckFlow.Web", "wwwroot", "ts", "deck-modules.ts"));
        var block = Regex.Match(source, @"const diagnosticRules = new Map<string, DiagnosticRule>\(\[(.*?)^\s*\]\);\s*$", RegexOptions.Singleline | RegexOptions.Multiline);
        Assert.True(block.Success, "The client diagnostic rule map was not found.");
        var names = Regex.Matches(block.Groups[1].Value, @"^\s*\['([^']+)',", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value).ToArray();
        var actual = names.ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(actual);
        Assert.Equal(names.Length, actual.Count);
        Assert.True(actual.SetEquals(Enum.GetNames<ModularDeckDiagnosticRule>()), "Client and server diagnostic rule names must match.");
    }
}
