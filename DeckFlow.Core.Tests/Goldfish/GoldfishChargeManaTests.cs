using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishChargeManaTests
{
    private const string Prism = "Pentad Prism";
    private const string Fixture = "Local Spectrum";
    private const string Text = "Sunburst (This artifact enters with a charge counter on it for each color of mana spent to cast it.)\n"
        + "Remove a charge counter from this artifact: Add one mana of any color.";

    private static GoldfishCardRules ChargeRules() => LocalRules("""
        { "card":"Local Spectrum", "note":"Sunburst artifact.",
          "chargeMana":{ "entersWith":"sunburst", "cost":"charge", "produces":"anyColor" } }
        """);

    [Fact]
    public void Cast_LocalArtifact_CountsEveryDistinctColorSpent()
    {
        var rules = ChargeRules();
        var artifact = ProfileArtifact(Fixture, rules, 3);
        var player = Player(rules, artifact);
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        player.Mana.Float(new Mana(ManaColor.Red, 1));
        Assert.True(player.Mana.Pay(artifact.CastingCost));
        Assert.True(player.Cast(1));

        Assert.Equal(3, Assert.Single(player.Board).Charge);
        Assert.Equal(3, player.Mana.Available);
        Assert.True(player.Mana.Pay(Pips(ManaColor.Black, ManaColor.White, ManaColor.Red)));
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void Cast_TwoGreenAndOneFlexibleUnit_CanSpendOnlyTwoColors()
    {
        var rules = ChargeRules();
        var artifact = ProfileArtifact(Fixture, rules, 3);
        var player = Player(rules, artifact);
        player.Mana.Float(new Mana(ManaColor.Green, 2));
        player.Mana.Float(new Mana(GoldfishMana.AnyColor, 1));
        Assert.True(player.Mana.Pay(artifact.CastingCost));
        Assert.True(player.Cast(1));
        Assert.Equal(2, Assert.Single(player.Board).Charge);
    }

    [Theory]
    [InlineData(ManaColor.Green, ManaColor.Blue, 2)]
    [InlineData(ManaColor.White, ManaColor.White, 1)]
    [InlineData(ManaColor.Colorless, ManaColor.Red, 1)]
    [InlineData(ManaColor.Colorless, ManaColor.Colorless, 0)]
    public void Cast_PrintedPrism_CountsColorsOnceAndIgnoresColorless(ManaColor first, ManaColor second, int expected)
    {
        var rules = GoldfishCardRules.Default;
        var prism = ProfileArtifact(Prism, rules);
        var player = Player(rules, prism);
        player.Mana.Float(new Mana(first, 1));
        player.Mana.Float(new Mana(second, 1));
        Assert.True(player.Mana.Pay(prism.CastingCost));
        Assert.True(player.Cast(1));

        Assert.Equal(expected, Assert.Single(player.Board).Charge);
        Assert.Equal(expected, player.Mana.Available);
    }

    [Theory]
    [InlineData(ManaColor.Blue, 0, 1)]
    [InlineData(ManaColor.Blue, 1, 2)]
    [InlineData(ManaColor.Red, 0, 2)]
    [InlineData(ManaColor.Blue | ManaColor.Green, 0, 2)]
    public void Cast_FlexibleManaRespectsRequiredColors_CountsOnlyDistinctColors(ManaColor second, int generic, int expected)
    {
        var rules = ChargeRules();
        var artifact = ProfileArtifact(Fixture, rules) with
        {
            CastingCost = Pips(ManaColor.Blue, second) with { Generic = generic },
        };
        var player = Player(rules, artifact);
        player.Mana.Float(new Mana(GoldfishMana.AnyColor, 2 + generic));
        Assert.True(player.Mana.Pay(artifact.CastingCost));
        Assert.True(player.Cast(1));

        Assert.Equal(expected, Assert.Single(player.Board).Charge);
    }

    [Fact]
    public void Cast_FlexibleSourceRequiredForBlue_CannotAlsoProduceAnotherColor()
    {
        var rules = ChargeRules();
        var artifact = ProfileArtifact(Fixture, rules, 3) with
        {
            CastingCost = Pips(ManaColor.Blue) with { Generic = 2 },
        };
        var player = Player(rules, artifact);
        player.Mana.Float(new Mana(ManaColor.Red, 2));
        player.Mana.Float(new Mana(GoldfishMana.AnyColor, 1));
        Assert.True(player.Mana.Pay(artifact.CastingCost));
        Assert.True(player.Cast(1));

        Assert.Equal(2, Assert.Single(player.Board).Charge);
    }

    [Fact]
    public void Cast_TwoBridPaidAsGeneric_CountsOnlyColorsActuallySpent()
    {
        var rules = ChargeRules();
        var artifact = ProfileArtifact(Fixture, rules, 3) with
        {
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Red, 2), new Symbol(ManaColor.Blue)] },
        };
        var player = Player(rules, artifact);
        player.Mana.Float(new Mana(ManaColor.Blue | ManaColor.Green, 3));
        Assert.True(player.Mana.Pay(artifact.CastingCost));
        Assert.True(player.Cast(1));

        Assert.Equal(2, Assert.Single(player.Board).Charge);
    }

    [Fact]
    public void Cast_FreePrism_DoesNotReuseColorsFromPreviousSpell()
    {
        var rules = GoldfishCardRules.Default;
        var prism = ProfileArtifact(Prism, rules);
        var player = Player(rules, prism, prism);
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        Assert.True(player.Mana.Pay(prism.CastingCost));
        Assert.True(player.Cast(1));
        Assert.True(player.Cast(2, free: true));

        Assert.Equal(2, Assert.Single(player.Board, p => p.Id == 1).Charge);
        Assert.Equal(0, Assert.Single(player.Board, p => p.Id == 2).Charge);
        Assert.Equal(2, player.Mana.Available);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pay_SparsePrism_SpendsOnlyCommittedChargesRegardlessOfTapState(bool tapped)
    {
        var sparse = Blank with { Name = Prism, Types = CardType.Artifact, IsPermanent = true };
        var player = Player(GoldfishCardRules.Default, sparse);
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
        var artifact = Assert.Single(player.Board);
        artifact.Charge = 2;
        if (tapped)
        {
            player.Tap(artifact);
        }

        Assert.Equal(2, player.Mana.Available);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Colorless)));
        Assert.False(player.Mana.Pay(Pips(ManaColor.Red, ManaColor.Blue, ManaColor.White)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Green, ManaColor.Green), spend: false));
        Assert.Equal(2, artifact.Charge);
        Assert.True(player.Mana.Pay(Pips(ManaColor.Red)));
        Assert.Equal(1, artifact.Charge);
        Assert.Equal(tapped, artifact.Tapped);
        Assert.True(player.Mana.Pay(Pips(ManaColor.Black)));
        Assert.Equal(0, artifact.Charge);
        Assert.Equal(tapped, artifact.Tapped);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Blue)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pay_DisabledPrism_SuppressesBothSunburstAndChargeSpending(bool sparse)
    {
        var rules = LocalRules("""{"card":"Pentad Prism","enabled":false}""");
        var prism = sparse
            ? Spell(Prism, 2) with { IsPermanent = true, Types = CardType.Artifact }
            : ProfileArtifact(Prism, rules);
        var player = Player(rules, prism);
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        player.Mana.Float(new Mana(ManaColor.Red, 1));
        Assert.True(player.Mana.Pay(prism.CastingCost));
        Assert.True(player.Cast(1));
        var artifact = Assert.Single(player.Board);
        Assert.Equal(0, artifact.Charge);

        artifact.Charge = 2;
        Assert.Equal(0, player.Mana.Available);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Blue)));
        Assert.Equal(2, artifact.Charge);
    }

    [Fact]
    public void Pay_ArtifactTapGrantAndTwoCharges_CanSpendAllThreeWithoutDoubleTapping()
    {
        var grant = Assert.Single(Profile(Card("Artifact mana fixture", "Legendary Creature",
            "Tap an untapped artifact you control: Add {U}.", "{2}{U}{U}", 4)).Library, c => c.Name == "Artifact mana fixture");
        var rules = GoldfishCardRules.Default;
        var player = Player(rules, ProfileArtifact(Prism, rules), grant);
        for (int id = 1; id <= 2; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }
        var artifact = Assert.Single(player.Board, p => p.Id == 1);
        artifact.Charge = 2;

        Assert.Equal(3, player.Mana.Available);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Red, ManaColor.Red, ManaColor.Red)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Red, ManaColor.Red, ManaColor.Blue)));
        Assert.True(artifact.Tapped);
        Assert.Equal(0, artifact.Charge);
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void Profile_ChargeManaOnNonartifact_RejectsRule()
    {
        var rules = ChargeRules();
        var error = Assert.Throws<InvalidDataException>(() => ProfileArtifact(Fixture, rules, type: "Enchantment"));
        Assert.Contains("chargeMana", error.Message);
    }

    [Theory]
    [InlineData("""{"entersWith":"sunburst","cost":"charge"}""")]
    [InlineData("""{"entersWith":"unknown","cost":"charge","produces":"anyColor"}""")]
    [InlineData("""{"entersWith":"sunburst","cost":"tap","produces":"anyColor"}""")]
    [InlineData("""{"entersWith":"sunburst","cost":"charge","produces":"colorless"}""")]
    [InlineData("""{"entersWith":"sunburst","cost":"charge","produces":"anyColor","extra":1}""")]
    public void Load_InvalidChargeMana_RejectsDefinition(string specification)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            { "card":"Local Spectrum", "note":"Invalid.", "chargeMana":{{specification}} }
            """));
        Assert.Contains("chargeMana", error.Message);
    }

    private static GoldfishCard ProfileArtifact(string name, GoldfishCardRules rules, int generic = 2, string type = "Artifact")
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, Text, "{" + generic + "}", generic), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, card => card.Name == name);
    }

    private static GoldfishPlayer Player(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static Cost Pips(params ManaColor[] colors) =>
        new() { Symbols = colors.Select(color => new Symbol(color)).ToArray() };
}
