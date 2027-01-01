using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies that only mana modes actually used can deal damage.</summary>
public sealed class GoldfishPainManaTests
{
    [Theory]
    [InlineData("Progress", ManaColor.White, ManaColor.Blue)]
    [InlineData("Dominance", ManaColor.Blue, ManaColor.Black)]
    [InlineData("Indulgence", ManaColor.Black, ManaColor.Red)]
    [InlineData("Impulse", ManaColor.Red, ManaColor.Green)]
    [InlineData("Unity", ManaColor.Green, ManaColor.White)]
    [InlineData("Hierarchy", ManaColor.White, ManaColor.Black)]
    [InlineData("Creativity", ManaColor.Blue, ManaColor.Red)]
    [InlineData("Resilience", ManaColor.Black, ManaColor.Green)]
    [InlineData("Conviction", ManaColor.Red, ManaColor.White)]
    [InlineData("Curiosity", ManaColor.Green, ManaColor.Blue)]
    public void Pay_SparseArtifact_ChargesOnlyActualColoredUses(string suffix, ManaColor first, ManaColor second)
    {
        var card = Blank with { Name = "Talisman of " + suffix, IsPermanent = true, Types = CardType.Artifact };
        var player = Player(card);
        Assert.Equal(1, player.Mana.Available);
        Assert.False(player.Mana.Pay(Pips(first, second)));
        Assert.True(player.Mana.Pay(Pips(first), spend: false));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Colorless)));
        Assert.Equal(40, player.Driver.Life);
        Assert.False(player.Mana.Pay(Pips(first)));
        player.Board[0].Tapped = false;
        Assert.True(player.Mana.Pay(Pips(second)));
        Assert.Equal(39, player.Driver.Life);
    }

    [Fact]
    public void Pay_DisabledPrintedArtifact_OnlyPrintedSafeManaRemains()
    {
        var card = Read("Talisman of Progress", """{"card":"Talisman of Progress","enabled":false}""");
        var player = Player(card);
        Assert.False(player.Mana.Pay(Pips(ManaColor.White)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Colorless)));
        Assert.Equal(40, player.Driver.Life);
    }

    [Fact]
    public void Pay_LocalManaModes_UsesOnlyConfiguredColorsAndPreservesReserve()
    {
        var card = Read("Test stone", """
            {"card":"Test stone","note":"One safe mode and two damaging colors.",
              "manaModes":{"safe":"colorless","damage":1,"colors":["white","blue"]}}
            """);
        var player = Player(card);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Red)));
        Assert.False(player.Mana.Pay(Pips(ManaColor.White), reserve: Pips(ManaColor.Blue)));
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.Equal(40, player.Driver.Life);
        player.Board[0].Tapped = false;
        Assert.True(player.Mana.Pay(Pips(ManaColor.Blue)));
        Assert.Equal(39, player.Driver.Life);
    }

    [Fact]
    public void Pay_ArtifactBlueGrant_MakesBlueSafeButDoesNotWaiveWhite()
    {
        var grant = Profile(Card("Fixture grant", "Creature", "Tap an untapped artifact you control: Add {U}.", "{2}{U}{U}", 4)).Library[0];
        var player = Player(Read("Talisman of Progress"), grant);
        Assert.True(player.Mana.Pay(Pips(ManaColor.Blue)));
        Assert.Equal(40, player.Driver.Life);
        Assert.False(player.Mana.Pay(Pips(ManaColor.White)));
        player.Board[0].Tapped = false;
        Assert.True(player.Mana.Pay(Pips(ManaColor.White)));
        Assert.Equal(39, player.Driver.Life);
    }

    [Fact]
    public void Pay_TwoArtifacts_RejectsLethalDamageBeforeTappingEither()
    {
        var player = Player(Read("Talisman of Progress"), Read("Talisman of Progress"));
        var cost = Pips(ManaColor.Blue, ManaColor.White);
        ((GoldfishGame)player.Driver).Life = 2;
        Assert.False(player.Mana.Pay(cost));
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        ((GoldfishGame)player.Driver).Life = 3;
        Assert.True(player.Mana.Pay(cost));
        Assert.Equal(1, player.Driver.Life);
    }

    [Fact]
    public void Pay_ReservedAnswerRequiresDamage_KeepsItSurvivableWithoutChargingInAdvance()
    {
        var player = Player(Read("Talisman of Progress"), Read("Talisman of Progress"));
        var spell = Pips(ManaColor.Blue);
        var answer = Pips(ManaColor.White);
        ((GoldfishGame)player.Driver).Life = 2;
        Assert.False(player.Mana.Pay(spell, reserve: answer));
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        ((GoldfishGame)player.Driver).Life = 3;
        Assert.True(player.Mana.Pay(spell, reserve: answer));
        Assert.Equal(2, player.Driver.Life);
        Assert.True(player.Mana.Pay(answer));
        Assert.Equal(1, player.Driver.Life);
    }

    [Fact]
    public void CanPayAfterDiscardMana_ColoredModeWouldBeLethal_DeclinesWithoutDiscard()
    {
        var skirge = Profile(Card("Skirge Familiar", "Creature", "Discard a card: Add {B}.", "{4}{B}", 5)).Library[0];
        var player = Player(Read("Talisman of Progress"), skirge);
        int hand = player.Hand.Count;
        var spell = Pips(ManaColor.Blue, ManaColor.Black);
        ((GoldfishGame)player.Driver).Life = 1;
        Assert.False(player.Mana.TryActivateDiscardManaFor(spell));
        Assert.Equal(hand, player.Hand.Count);
        ((GoldfishGame)player.Driver).Life = 2;
        Assert.True(player.Mana.TryActivateDiscardManaFor(spell));
        Assert.True(player.Mana.Pay(spell));
        Assert.Equal(1, player.Driver.Life);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_OneLifeAndBlueReserve_UsesSafeColorlessAndKeepsIsland(bool discard)
    {
        var artifact = Read("Talisman of Progress");
        var player = discard
            ? Player(artifact, Profile(Card("Skirge Familiar", "Creature", "Discard a card: Add {B}.", "{4}{B}", 5)).Library[0])
            : Player(artifact);
        var island = new GoldfishCard { Name = "Island", IsLand = true, LandMana = new Mana(ManaColor.Blue, 1) };
        player.Board.Add(new GoldfishPlayer.Permanent(island, 7, 0, true, false, 0));
        ((GoldfishGame)player.Driver).Life = 1;

        var cost = new Cost { Generic = 1, Symbols = discard ? [new Symbol(ManaColor.Black)] : [] };
        var reserve = Pips(ManaColor.Blue);
        if (discard)
        {
            int hand = player.Hand.Count;
            Assert.True(player.Mana.CanPayAfterDiscardMana(cost, reserve: reserve));
            Assert.Equal(hand, player.Hand.Count);
            Assert.True(player.Mana.TryActivateDiscardManaFor(cost, reserve: reserve));
        }

        Assert.True(player.Mana.Pay(cost, spend: false, reserve: reserve));
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        Assert.True(player.Mana.Pay(cost, reserve: reserve));
        Assert.True(player.Board[0].Tapped);
        Assert.False(player.Board[^1].Tapped);
        Assert.True(player.Mana.Pay(reserve));
        Assert.Equal(1, player.Driver.Life);
    }

    private static GoldfishCard Read(string name, string? json = null)
    {
        var rules = json is null ? GoldfishCardRules.Default : GoldfishMerchantTests.LocalRules(json);
        var source = Card(name, "Artifact", $"{{T}}: Add {{C}}.\n{{T}}: Add {{W}} or {{U}}. {name} deals 1 damage to you.", "{2}", 2)
            with
        {
            ProducedMana = ["C", "W", "U"],
        };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static Cost Pips(params ManaColor[] colors) =>
        new() { Symbols = colors.Select(color => new Symbol(color)).ToArray() };

    private static GoldfishPlayer Player(params GoldfishCard[] cards)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(Deck([Blank], cards), null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        for (int id = 1; id <= cards.Length; id++)
        {
            player.Hand.Remove(id);
            player.Resolve(id);
        }
        return player;
    }
}
