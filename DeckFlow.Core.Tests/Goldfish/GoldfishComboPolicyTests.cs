using System.Text;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishComboPolicyTests
{
    [Theory]
    [InlineData("Niv-Mizzet, Ghost Counsel", "Starving Revenant")]
    [InlineData("Niv-Mizzet, Ghost Counsel", "Sheoldred, the Apocalypse")]
    [InlineData("Enduring Tenacity", "Revival // Revenge")]
    public void BuildAttempts_FinitePair_KeepsPriorityWithoutGrantingAWin(string first, string second)
    {
        GoldfishCombo pair = new([second.ToLowerInvariant(), first]);
        var attempt = Assert.Single(GoldfishCombos.BuildAttempts([], [pair]));
        Assert.True(attempt.ResolveIndividually);
        Assert.Equal(pair.CardNames, attempt.CardNames);
        Assert.False(Assert.Single(GoldfishCombos.BuildAttempts([], [new([first, second, "Another piece"])]))
            .ResolveIndividually);
    }

    [Fact]
    public void Read_AlternatePieces_AcceptsOnlyBundledPolicy()
    {
        const string policy = """
            {"note":"Resolve real effects.","resolveIndividually":[{"pieces":["Foo","Bar","Baz"]}]}
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(policy));
        var errors = new List<string>();
        var definition = new GoldfishCardRuleReader("policy.json", errors).Read(stream, local: false);
        Assert.Empty(errors);
        Assert.NotNull(definition?.ComboPolicy);
        var alternate = new GoldfishCombo(["Baz", "FOO", "Bar"]);
        var attempt = Assert.Single(GoldfishCombos.BuildAttempts([], [alternate], definition.ComboPolicy));
        Assert.True(attempt.ResolveIndividually);
        Assert.Throws<InvalidDataException>(() => LocalRules(policy));
    }

    [Theory]
    [InlineData("""[{"pieces":["Foo"]}]""")]
    [InlineData("""[{"pieces":["Foo","foo"]}]""")]
    [InlineData("""[{"pieces":["Foo"," Bar"]}]""")]
    [InlineData("""[{"pieces":["Foo","Bar"]},{"pieces":["bar","Foo"]}]""")]
    [InlineData("""[{"pieces":["Foo","Bar"],"automaticWin":true}]""")]
    [InlineData("""[{"pieces":["Foo","Bar","Baz","Qux","Zed"]}]""")]
    public void Read_UnsafeOrAmbiguousComboPolicy_Rejects(string rows)
    {
        string policy = $$"""{"note":"Resolve the effects.","resolveIndividually":{{rows}}}""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(policy));
        var errors = new List<string>();
        new GoldfishCardRuleReader("policy.json", errors).Read(stream, local: false);
        Assert.Contains(errors, message => message.Contains("resolveIndividually", StringComparison.Ordinal));
    }
}
