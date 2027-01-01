using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishConditionalManaTests
{
    private const string Amber = "Mox Amber";
    private const string Opal = "Mox Opal";
    private const string Halfling = "Delighted Halfling";
    private const string AmberLine = "{T}: Add one mana of any color among legendary creatures and planeswalkers you control.";
    private const string OpalLine = "Metalcraft — {T}: Add one mana of any color. Activate only if you control three or more artifacts.";
    private const string Restricted = "{T}: Add one mana of any color. Spend this mana only to cast a legendary spell, and that spell can't be countered.";
    private const string Colorless = "{T}: Add {C}.";
    private const string Creature = "Creature — Citizen";
    private const string Artifact = "Legendary Artifact";
    private static Cost Colored(ManaColor color, bool legendary = false) =>
        new() { LegendarySpell = legendary, Symbols = [new Symbol(color)] };

    [Theory]
    [InlineData(Amber, Artifact, AmberLine)]
    [InlineData(Opal, Artifact, OpalLine)]
    [InlineData(Halfling, Creature, Colorless + "\n" + Restricted)]
    public void Profile_DisabledOrStale_OnlyKeepsAnIndependentColorlessMode(string name, string type, string text)
    {
        var active = Read(name, type, text, GoldfishCardRules.Default);
        Assert.All(active.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Check(Read(name, type, text, disabled));
        Check(Read(name, type, text + " Draw a card.", GoldfishCardRules.Default));
        Check(Read(name, type, text + "\n" + text.Split('\n')[^1], GoldfishCardRules.Default));

        void Check(GoldfishCard card)
        {
            bool safe = name == Halfling;
            Assert.Equal(default, card.ConditionalMana);
            Assert.False(card.PermanentMana.LegendaryColorChoice);
            Assert.Equal(safe ? new Mana(ManaColor.Colorless, 1) : default, card.PermanentMana);
            Assert.NotEqual(GoldfishLineStatus.Read, card.Lines[^1].Status);
            if (safe)
            {
                Assert.Equal(GoldfishLineStatus.Read, card.Lines[0].Status);
            }
        }
    }

    [Fact]
    public void Profile_IncompleteOrWrongSource_DoesNotBindFromName()
    {
        Assert.Equal(default, Read(Amber, Creature, AmberLine, GoldfishCardRules.Default).PermanentMana);
        Assert.Equal(default, Read(Halfling, Creature, Restricted, GoldfishCardRules.Default).PermanentMana);
        Assert.Equal(default, Read(Opal, Creature, OpalLine, GoldfishCardRules.Default).PermanentMana);
    }

    [Fact]
    public void Pay_AlternateLegendarySource_FollowsCurrentColorsWithoutIdentityOrOtherPermanentTypes()
    {
        const string name = "Glass Lens";
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = name,
            note = "Uses eligible legendary colors.",
            conditionalMana = new { line = AmberLine, requires = "artifact", tap = true, amount = 1, condition = "legendaryColors" },
        }));
        var source = Read(name, Artifact, AmberLine, rules);
        var walker = Blank with { Name = "Walker", IsLegendary = true, IsPlaneswalker = true, PermanentColors = ManaColor.Red };
        var relic = Blank with { Name = "Relic", IsLegendary = true, Types = CardType.Artifact, PermanentColors = ManaColor.Blue };
        var player = Open(rules, source, walker, GreenLegend, relic);
        Deploy(player, 1);
        Deploy(player, 4);
        Assert.Equal(0, player.Mana.Available);
        var red = Deploy(player, 2);
        var green = Deploy(player, 3);
        Assert.True(player.Mana.Pay(Colored(ManaColor.Green), spend: false));
        Assert.True(player.Mana.Pay(Colored(ManaColor.Red), spend: false));
        Assert.False(player.Mana.Pay(Colored(ManaColor.Blue), spend: false));
        player.Remove(red);
        Assert.False(player.Mana.Pay(Colored(ManaColor.Red), spend: false));
        player.Remove(green);
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(Opal)]
    [InlineData("Glass Gem")]
    public void Pay_OverriddenArtifactThreshold_CountsAndLosesTreasures(string name)
    {
        string line = OpalLine.Replace("Metalcraft — ", "").Replace("three", "two");
        var rules = LocalRules(ThresholdRule(name, line, 2));
        var player = Open(rules, Read(name, Artifact, line, rules));
        Deploy(player, 1);
        Assert.Equal(0, player.Mana.Available);
        player.MakeTokens(GoldfishTokenType.Treasure, 1);
        Assert.Equal(2, player.Mana.Available);
        player.Mana.Treasure = 0;
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false, ManaColor.Green, false, false)]
    [InlineData(false, ManaColor.Colorless, true, false)]
    [InlineData(true, ManaColor.Green, true, true)]
    [InlineData(true, ManaColor.Colorless, true, false)]
    public void Pay_AlternateCreature_ProtectsOnlyColoredLegendaryPayments(bool legendary, ManaColor color, bool canPay, bool protects)
    {
        const string name = "Lantern Bearer";
        var rules = LocalRules(RestrictedRule(name));
        var player = Open(rules, Read(name, Creature, Colorless + "\n" + Restricted, rules));
        var source = Deploy(player, 1);
        Assert.Equal(canPay, player.Mana.Pay(Colored(color, legendary)));
        Assert.Equal(canPay, source.Tapped);
        var spell = Blank with { IsLegendary = legendary };
        Assert.Equal(protects, TableCounterspell.CannotBeCountered(player.Mana.ApplyPaidSpellProtection(spell)));
        Assert.False(TableCounterspell.CannotBeCountered(player.Mana.ApplyPaidSpellProtection(spell)));
    }

    [Theory]
    [InlineData(Amber, AmberLine, false)]
    [InlineData(Amber, AmberLine, true)]
    [InlineData(Opal, OpalLine, false)]
    [InlineData(Opal, OpalLine, true)]
    public void Pay_AdditionalSacrifice_RechecksConditionalSourceForPersistentAnswer(string name, string line, bool backup)
    {
        var rules = GoldfishCardRules.Default;
        var source = Read(name, Artifact, line, rules);
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1) };
        var player = Open(rules, swamp, source, GreenLegend, Blank with { Types = CardType.Artifact }, GreenLegend);
        Deploy(player, 1);
        Deploy(player, 2);
        var victim = Deploy(player, 3);
        Deploy(player, 4);
        if (backup)
        {
            Deploy(player, 5);
        }

        Assert.Equal(backup, player.Mana.Pay(Colored(ManaColor.Black), spend: false, reserve: Colored(ManaColor.Green),
            persistentReserve: true, sacrifice: victim));
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        Assert.Empty(player.Graveyard);
    }

    [Theory]
    [InlineData(Amber, AmberLine, false)]
    [InlineData(Amber, AmberLine, true)]
    [InlineData(Opal, OpalLine, false)]
    [InlineData(Opal, OpalLine, true)]
    public void PlanRituals_AfterCreatureSacrifice_RemovesItsColorAndArtifactContribution(string name, string line, bool backup)
    {
        var rules = GoldfishCardRules.Default;
        var source = Read(name, Artifact, line, rules);
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1) };
        var ritual = Spell("Culling the Weak", 1) with { Types = CardType.Instant, CastingCost = Colored(ManaColor.Black) };
        var player = Open(rules, swamp, source, GreenLegend, Blank with { Types = CardType.Artifact }, GreenLegend, ritual);
        Deploy(player, 1);
        Deploy(player, 2);
        Deploy(player, 3);
        Deploy(player, 4);
        if (backup)
        {
            Deploy(player, 5);
        }

        var cost = Colored(ManaColor.Green) with { Generic = 4 };
        var plan = player.Mana.PlanRituals(cost);
        Assert.Equal(backup, plan is not null);
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        Assert.Contains(6, player.Hand);
        Assert.Empty(player.Graveyard);
        if (backup)
        {
            Assert.True(player.Mana.CastRituals(plan!));
            Assert.True(player.Mana.Pay(cost));
        }
    }

    [Fact]
    public void Load_UnknownOrContradictoryFields_RejectsEntireDocument()
    {
        const string name = "Glass Gem";
        string rule = ThresholdRule(name, OpalLine, 3);
        foreach (string bad in new[]
        {
            ThresholdRule(name, OpalLine, 2),
            rule.Replace("minimumArtifacts", "noCondition"),
            rule.Replace("artifact\"", "land\""),
            rule.Replace("\"amount\":1", "\"amount\":2"),
            rule.Replace("\"tap\":true", "\"tap\":false"),
            rule.Replace("\"count\":3", "\"count\":3,\"extra\":1"),
            RestrictedRule(name, uncounterable: false),
            RestrictedRule(name, alternative: "{T}: Add {W}."),
        })
        {
            var error = Assert.Throws<InvalidDataException>(() => LocalRules(bad));
            Assert.Contains("conditionalMana", error.Message);
        }

        var rules = LocalRules(rule);
        Assert.Throws<InvalidDataException>(() => Read(name, Artifact, OpalLine + " Draw a card.", rules));
        Assert.Throws<InvalidDataException>(() => Read(name, Creature, OpalLine, rules));
        Assert.Throws<InvalidDataException>(() => Read(name, Artifact, OpalLine + "\n" + OpalLine, rules));
    }

    [Theory]
    [InlineData(Amber, AmberLine, false)]
    [InlineData(Amber, AmberLine, true)]
    [InlineData(Opal, OpalLine, false)]
    [InlineData(Opal, OpalLine, true)]
    public void Pay_TappedArtifactLandSacrificed_RechecksConditionalReserve(string name, string line, bool backup)
    {
        var rules = GoldfishCardRules.Default;
        var source = Read(name, Artifact, line, rules);
        var land = GreenLegend with { IsLand = true, Types = GreenLegend.Types | CardType.Land };
        var player = Open(rules, land, source, Blank with { Types = CardType.Artifact }, GreenLegend, Spell("Rain of Filth", 1));
        var victim = Deploy(player, 1);
        victim.AnimatedBasePower = 1;
        player.Tap(victim);
        Deploy(player, 2);
        Deploy(player, 3);
        if (backup)
        {
            Deploy(player, 4);
        }
        Assert.True(player.Hand.Remove(5));
        player.Resolve(5);
        Assert.True(player.Mana.Pay(Colored(ManaColor.Black), spend: false));
        Assert.Equal(backup, player.Mana.Pay(Colored(ManaColor.Black), spend: false, reserve: Colored(ManaColor.Green)));
        Assert.Contains(victim, player.Board);
        Assert.True(player.Mana.Pay(Colored(ManaColor.Black), reserve: backup ? Colored(ManaColor.Green) : null));
        Assert.DoesNotContain(victim, player.Board);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_AnimatedLandHelpsDrum_CannotAlsoTapForMana(bool landFirst)
    {
        var rules = GoldfishCardRules.Default;
        var drum = Read("Springleaf Drum", "Artifact", "{T}, Tap an untapped creature you control: Add one mana of any color.", rules);
        var player = Open(rules, drum, Land with { LandMana = new Mana(ManaColor.Green, 1) });
        if (!landFirst)
        {
            Deploy(player, 1);
        }
        var land = Deploy(player, 2);
        land.AnimatedBasePower = 1;
        if (landFirst)
        {
            Deploy(player, 1);
        }
        Assert.False(player.Mana.Pay(GoldfishCostParser.Parse("{B}{G}")));
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        Assert.True(player.Mana.Pay(Colored(ManaColor.Black)));
        Assert.Contains(land, player.Board);
        Assert.All(player.Board, piece => Assert.True(piece.Tapped));
    }

    [Theory]
    [InlineData(Amber, AmberLine)]
    [InlineData(Opal, OpalLine)]
    public void Pay_ConditionLost_StillReservesIndependentArtifactGrant(string name, string line)
    {
        var rules = GoldfishCardRules.Default;
        var source = Read(name, Artifact, line, rules);
        var grant = Read("Worker", Creature, "Tap an untapped artifact you control: Add {U}.", rules);
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1) };
        var player = Open(rules, swamp, source, GreenLegend, Blank with { Types = CardType.Artifact }, grant);
        Deploy(player, 1);
        Deploy(player, 2);
        var victim = Deploy(player, 3);
        player.Tap(Deploy(player, 4));
        Deploy(player, 5);
        Assert.True(player.Mana.Pay(Colored(ManaColor.Black), spend: false, reserve: Colored(ManaColor.Blue), sacrifice: victim));
        Assert.False(player.Mana.Pay(Colored(ManaColor.Black), spend: false, reserve: Colored(ManaColor.Green), sacrifice: victim));
    }

    private static string ThresholdRule(string name, string line, int count) =>
        JsonSerializer.Serialize(new
        {
            card = name,
            note = "Requires artifacts.",
            conditionalMana = new { line, requires = "artifact", tap = true, amount = 1, condition = "minimumArtifacts", count },
        });

    private static string RestrictedRule(string name, bool uncounterable = true, string alternative = Colorless) =>
        JsonSerializer.Serialize(new
        {
            card = name,
            note = "Grants restricted mana.",
            conditionalMana = new { line = Restricted, requires = "creature", tap = true, amount = 1, condition = "legendarySpell", uncounterable, alternative },
        });

    private static GoldfishCard GreenLegend => Blank with
    {
        Name = "Green Legend",
        Types = CardType.Creature | CardType.Artifact,
        IsCreature = true,
        IsPermanent = true,
        IsLegendary = true,
        PermanentColors = ManaColor.Green,
    };

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules rules)
    {
        var data = Card(name, type, text) with { ProducedMana = ["W", "U", "B", "R", "G", "C"] };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }).Player!;
        player.Open();
        player.StartOwnTurn();
        return player;
    }

    private static GoldfishPlayer.Permanent Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        var card = player.Card(id);
        var source = new GoldfishPlayer.Permanent(card, id, -1, card.IsLand, false, card.Power);
        player.Board.Add(source);
        return source;
    }
}
