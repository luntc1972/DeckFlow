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

    [Theory]
    [InlineData("Bristly Bill, Spine Sower", "Lonis, Genetics Expert", "Academy Manufactor")]
    [InlineData("Bristly Bill, Spine Sower", "Lonis, Genetics Expert", "Jaheira, Friend of the Forest")]
    [InlineData("Lonis, Genetics Expert", "Extruder", null)]
    [InlineData("Peregrin Took", "Nuka-Cola Vending Machine", null)]
    [InlineData("Nuka-Cola Vending Machine", "Academy Manufactor", "Extruder")]
    public void BuildAttempts_RegisteredLoopWithoutLiveAbilities_NeverAwardsCatalogWin(string first, string second, string? third)
    {
        string[] pieces = third is null ? [second, first] : [third, second, first];
        GoldfishCombo combo = new(pieces, GoldfishComboResult.Win);
        Assert.Empty(GoldfishCombos.BuildAttempts([], [combo]));
        Assert.Empty(GoldfishCombos.AddTableAttempts([], [], [combo]));
    }

    [Fact]
    public void Read_BoundedLoop_UsesUnorderedPiecesAndRejectsUnverifiedWin()
    {
        const string policy = """
            {"note":"Replay the loop.","resolveIndividually":[{"pieces":["Foo","Bar"]}],
             "boundedLoops":[{"activate":"sacrificeFoodForDraw","foodCost":2,"pieces":["Baker","Machine"]}]}
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(policy));
        var errors = new List<string>();
        var definition = new GoldfishCardRuleReader("policy.json", errors).Read(stream, local: false);
        Assert.Empty(errors);
        Assert.NotNull(definition?.ComboPolicy);
        var combo = new GoldfishCombo(["MACHINE", "baker"], GoldfishComboResult.Win);
        Assert.Empty(GoldfishCombos.BuildAttempts([], [combo], definition.ComboPolicy));
        Assert.Throws<InvalidDataException>(() => LocalRules(policy));
    }

    [Theory]
    [InlineData("""{"activate":"sacrificeFoodForDraw","pieces":["Foo","Bar"]}""")]
    [InlineData("""{"activate":"sacrificeFoodForDraw","pieces":["One","Two","Three"]}""")]
    [InlineData("""{"activate":"doubleCreatureCounters","pieces":["One","Two","Three"]}""")]
    [InlineData("""{"activate":"doubleCreatureCounters","fuel":"treasure","pieces":["One","Two","TWO"]}""")]
    [InlineData("""{"activate":"sacrificeArtifactForCounter","pieces":["One","Two"],"automaticWin":true}""")]
    [InlineData("""{"activate":"sacrificeFoodForDraw","foodCost":0,"pieces":["One","Two"]}""")]
    [InlineData("""{"activate":"sacrificeFoodForDraw","pieces":["One","Two"]}""")]
    [InlineData("""{"activate":"freeWin","pieces":["One","Two"]}""")]
    public void Read_InvalidOrAmbiguousLoop_Rejects(string loop)
    {
        string policy = $$"""
            {"note":"Reject duplicate or invalid replay.","resolveIndividually":[{"pieces":["Foo","Bar"]}],"boundedLoops":[{{loop}}]}
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(policy));
        var errors = new List<string>();
        new GoldfishCardRuleReader("policy.json", errors).Read(stream, local: false);
        Assert.Contains(errors, error => error.Contains("boundedLoops", StringComparison.Ordinal));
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
