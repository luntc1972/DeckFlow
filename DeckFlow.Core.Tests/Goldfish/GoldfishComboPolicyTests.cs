using System.Text;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishComboPolicyTests
{
    [Theory]
    [InlineData(GoldfishComboResult.Mana)]
    [InlineData(GoldfishComboResult.ColoredMana)]
    public void HasPayoff_PrintedCounterCost_ManaCannotRepeatIt(GoldfishComboResult result)
    {
        const string name = "Lieutenant Commander Data";
        var deck = GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(name,
            "Legendary Artifact Creature — Android Officer",
            "Whenever a player casts a noncreature spell, put a +1/+1 counter on Lieutenant Commander Data.\n"
            + "{1}, Remove three counters from among creatures you control: Draw a card.", "{1}{W}{U}", 3));
        var card = deck.Library.Single(c => c.Name == name);
        Assert.Contains(card.Effects, effect => effect.PrintedActivation?.CreatureCounters == 3);
        var combo = new GoldfishCombo(["Engine"], result);

        Assert.False(combo.HasPayoff([card]));
        Assert.Empty(GoldfishCombos.BuildAttempts([card], [combo]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HasPayoff_MandatoryLifeLoss_CannotAssumeSurvivalThroughFinalDraw(bool win)
    {
        var draw = new Effect(EffectKind.Draw, Trigger.Activation, 2)
        {
            ActivationCost = new Cost { Generic = 1 },
            DrawLifeLoss = 1,
            WinIfLibraryEmpty = win,
        };
        var card = new GoldfishCard { Name = "Archivist", IsPermanent = true, Effects = [draw] };
        var combo = new GoldfishCombo(["Engine"], GoldfishComboResult.ColoredMana);

        Assert.False(combo.HasPayoff([card]));
        Assert.True(combo.HasPayoff([card with { Effects = [draw with { DrawLifeLoss = 0 }] }]));
    }

    [Fact]
    public void HasPayoff_NonmanaResources_ManaCannotReplaceThem()
    {
        var draw = new Effect(EffectKind.Draw, Trigger.Activation, 1) { ActivationCost = new Cost() };
        var combo = new GoldfishCombo(["Engine"], GoldfishComboResult.ColoredMana);
        var card = new GoldfishCard { Name = "Archivist", IsPermanent = true };
        Effect[] limited =
        [
            draw with { ActivationTaps = true },
            draw with { ActivationCost = new Cost { Life = 1 } },
            draw with { ActivationFoodCost = 1 },
            draw with { ActivationExilesCreature = true },
            draw with { ActivationForeshadowCost = 1 },
            draw with { ActivationCreatures = 1 },
            draw with { PrintedActivation = new(0, true, null, null) },
            draw with { PrintedActivation = new(0, false, null, null, SacrificeLandAtLife: 2) },
        ];

        Assert.All(limited, effect => Assert.False(combo.HasPayoff([card with { Effects = [effect] }])));
    }

    [Theory]
    [InlineData(EffectKind.Draw)]
    [InlineData(EffectKind.RevealLandOrDraw)]
    [InlineData(EffectKind.OpponentLifeLoss)]
    [InlineData(EffectKind.TargetOpponentLifeLoss)]
    public void HasPayoff_RepeatableActivation_RequiresTheManaColor(EffectKind kind)
    {
        var activation = new Effect(kind, Trigger.Activation, 1) { ActivationCost = GoldfishCostParser.Parse("{U}") };
        var card = new GoldfishCard { Name = "Outlet", IsPermanent = true, Effects = [activation] };
        var plain = new GoldfishCombo(["Engine"], GoldfishComboResult.Mana);
        var colored = new GoldfishCombo(["Engine"], GoldfishComboResult.ColoredMana);

        Assert.False(plain.HasPayoff([card]));
        Assert.True(colored.HasPayoff([card]));
        var generic = activation with { ActivationCost = GoldfishCostParser.Parse("{2}") };
        Assert.True(plain.HasPayoff([card with { Effects = [generic] }]));
    }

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
    public void Read_InvestigationPolicy_UsesConfiguredGoalsWithoutChangingSafetyLimits()
    {
        const string policy = """
            {"note":"Alternate stopping policy.","resolveIndividually":[{"pieces":["Foo","Bar"]}],
             "investigation":{"counterGoal":12,"extraTriggerGoal":5,"reserveTriggers":16}}
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(policy));
        var errors = new List<string>();
        var definition = new GoldfishCardRuleReader("policy.json", errors).Read(stream, local: false);
        Assert.Empty(errors);
        Assert.NotNull(definition?.ComboPolicy);
        Assert.Equal(new GoldfishComboPolicy.InvestigationPlan(12, 5, 16), definition.ComboPolicy.Investigation);
        var plan = definition.ComboPolicy;
        Assert.True(plan.RepeatInvestigation(11, false, 17, null));
        Assert.False(plan.RepeatInvestigation(12, false, 17, null));
        Assert.False(plan.RepeatInvestigation(5, true, 17, null));
        Assert.True(plan.RepeatInvestigation(4, true, 17, null));
        Assert.False(plan.RepeatInvestigation(4, true, 16, 10));
        Assert.False(new GoldfishComboPolicy([]).RepeatInvestigation(0, false, 100, 10));
        Assert.Throws<InvalidDataException>(() => LocalRules(policy));
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 2, 1)]
    [InlineData(2, 1, 0)]
    public void Read_InvalidInvestigationGoals_Rejects(int goal, int extra, int reserve)
    {
        string policy = $$"""
            {"note":"Invalid policy.","resolveIndividually":[{"pieces":["Foo","Bar"]}],
             "investigation":{"counterGoal":{{goal}},"extraTriggerGoal":{{extra}},"reserveTriggers":{{reserve}}} }
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(policy));
        var errors = new List<string>();
        new GoldfishCardRuleReader("policy.json", errors).Read(stream, local: false);
        Assert.Contains(errors, error => error.Contains("investigation", StringComparison.Ordinal));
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
