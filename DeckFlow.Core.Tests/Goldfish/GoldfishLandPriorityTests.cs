using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises priority between activated land abilities and the triggers they produce.</summary>
public sealed class GoldfishLandPriorityTests
{
    [Fact]
    public void Activate_Proliferate_PaysBeforePriorityAndAppliesAfterResponses()
    {
        var land = Assert.Single(Profile(Card("Test site", "Land", "{4}, {T}: Proliferate.")).Library,
            c => c.Name == "Test site");
        var hero = TableTestDecks.Creature("Hero", 1);
        var deck = Deck([Blank], [land, hero]);
        GoldfishPlayer? paying = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || !paying.Board[0].Tapped)
                {
                    return;
                }
                Assert.Equal(0, paying.Mana.Available);
                Assert.Equal(1, paying.Board[1].PowerCounters);
                paying.Board[1].PowerCounters = 0;
                responded = true;
            },
        };
        var game = Table(deck, Deck([Blank], []), pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Assert.True(player.Hand.Remove(1));
            player.EnterLand(1);
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            player.Board[1].PowerCounters = 1;
            player.Mana.Float(new Mana(ManaColor.Colorless, 4));
            paying = player;
            player.Policy.Activate();
            paying = null;
            Assert.Equal(0, player.Board[1].PowerCounters);
        });
        Assert.True(responded);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("noCharge")]
    [InlineData("otherFace")]
    public void Activate_ProliferateSourceChanges_ResolvesOnceWithoutReactivating(string response)
    {
        var site = Land with
        {
            Name = "Proliferating site",
            LandMana = default,
            Effects = [new Effect(EffectKind.Proliferate, Trigger.Activation, 1)
            {
                ActivationCost = new Cost { Generic = 1 },
                MinimumCharge = 1,
            }],
        };
        var deck = Deck([Blank], [site, TableTestDecks.Creature("Hero", 1)]);
        GoldfishPlayer? paying = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || paying.Mana.Available != 1)
                {
                    return;
                }

                var source = paying.Board[0];
                if (response == "removed")
                {
                    paying.Remove(source);
                }
                else if (response == "noCharge")
                {
                    source.Charge = 0;
                }
                else
                {
                    source.SetFace(site with { Effects = [] });
                }
                responded = true;
            },
        };
        var game = Table(deck, Deck([Blank], []), pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Assert.True(player.Hand.Remove(1));
            player.EnterLand(1);
            player.Board[0].Charge = 1;
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            var hero = player.Board[1];
            hero.PowerCounters = 1;
            player.Mana.Float(new Mana(ManaColor.Colorless, 2));
            paying = player;
            player.Policy.Activate();
            paying = null;
            Assert.Equal(2, hero.PowerCounters);
            Assert.Equal(1, player.Mana.Available);
        });
        Assert.True(responded);
    }

    [Theory]
    [InlineData(true, 3, false)]
    [InlineData(true, 4, true)]
    [InlineData(false, 3, false)]
    [InlineData(false, 4, true)]
    public void Activate_TokenCopyWithTapCost_ReservesOnlyItself(bool stack, int clues, bool legal)
    {
        var site = Assert.Single(Profile(Card("Test site", "Land", "{4}, {T}: Proliferate.")).Library,
            c => c.Name == "Test site");
        var deck = Deck([Blank], [site, GoldfishJaheiraTests.Jaheira]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = Table(deck, Deck([Blank], []), pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            var hero = Assert.Single(player.Board);
            hero.PowerCounters = 1;
            var copy = new GoldfishPlayer.Permanent(player.Card(1), -1, game.Turn, true, false, 0);
            player.Board.Add(copy);
            player.MakeTokens(GoldfishTokenType.Clue, clues);
            player.Policy.Activate();
            Assert.Equal(legal, copy.Tapped);
            Assert.Equal(legal ? 2 : 1, hero.PowerCounters);
            Assert.Equal(clues, player.ResourceTokenCount(GoldfishTokenType.Clue));
            Assert.All(player.Board.Where(piece => piece.ResourceToken == GoldfishTokenType.Clue), piece => Assert.Equal(legal, piece.Tapped));
        });
    }

    [Fact]
    public void Activate_SearchObserver_WaitsForTriggerBeforeChoosingGraveyardTarget()
    {
        var artifact = Blank with { Name = "Relic", Types = CardType.Artifact, IsPermanent = true };
        var fair = Land with { Name = "Inventors' Fair" };
        var ruins = Land with { Name = "Academy Ruins" };
        var deck = Deck([Blank], [fair, ruins, artifact, artifact, artifact, artifact, Blank, artifact]);
        var observer = Assert.Single(Profile(Card("Archivist of Oghma", "Creature — Halfling Cleric",
            "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2)).Library,
            c => c.Name == "Archivist of Oghma");
        GoldfishPlayer? paying = null;
        bool sawActivation = false;
        GoldfishPlayer? observing = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || !paying.Graveyard.Contains(1))
                {
                    return;
                }
                Assert.False(Assert.Single(paying.Board, p => p.Id == 2).Tapped);
                if (paying.Library.Contains(8))
                {
                    Assert.DoesNotContain(8, paying.Hand);
                    sawActivation = true;
                    return;
                }
                Assert.True(sawActivation);
                Assert.Contains(8, paying.Hand);
                Assert.Equal(40, observing!.Driver.Life);
                Assert.True(paying.TakeFromGraveyard(3));
                responded = true;
            },
        };
        var game = Table(deck, Deck([Blank], [observer]), pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var rival = game.Seats[1].Player;
            Assert.True(rival.Hand.Remove(1));
            rival.Resolve(1);
            var player = seat.Player;
            for (int id = 1; id <= 6; id++)
            {
                Assert.True(player.Hand.Remove(id));
                if (id <= 2)
                {
                    player.EnterLand(id);
                }
                else if (id == 3)
                {
                    player.RecordGraveyardCard(id);
                }
                else
                {
                    player.Resolve(id);
                }
            }
            player.Mana.Float(new Mana(ManaColor.Blue, 6));
            observing = rival;
            paying = player;
            player.Policy.Activate();
            paying = null;
            Assert.Equal(41, rival.Driver.Life);
            Assert.Contains(8, player.Hand);
            Assert.False(Assert.Single(player.Board, p => p.Id == 2).Tapped);
        });
        Assert.True(responded);
    }

    private static TableGame Table(GoldfishDeck active, GoldfishDeck rival, GoldfishStackPilot? pilot) =>
        new([active, rival, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
}
