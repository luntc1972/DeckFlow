using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Physical artifact-token state and the native Vending Machine producer.</summary>
public sealed class ArtifactTokenStateTests
{
    [Fact]
    public void Profile_VendingMachine_ReadsTheFoodActivationAndSacrificeTrigger()
    {
        GoldfishCard card = VendingMachine();

        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Effect food = Assert.Single(card.Effects, effect => effect.Kind == EffectKind.Food);
        Assert.Equal(Trigger.Activation, food.Trigger);
        Assert.Equal(1, food.ActivationCost?.Generic);
        Assert.True(food.ActivationTaps);
        Effect treasure = Assert.Single(card.Effects, effect => effect.Kind == EffectKind.Treasure);
        Assert.Equal(Trigger.TokenSacrificed, treasure.Trigger);
        Assert.Equal(GoldfishTokenType.Food, treasure.TokenType);
    }

    [Fact]
    public void SacrificingFood_VendingTreasureCannotPayUntilItsControllersUntap()
    {
        TableGame game = Setup(VendingMachine());
        GoldfishPlayer player = game.Seats[0].Player;

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                player.Resolve(1);
                player.Mana.Float(new Mana(ManaColor.Colorless, 3));
                player.Policy.Activate();
                Assert.True(Assert.Single(player.Board, piece => piece.Card.Name == "Nuka-Cola Vending Machine").Tapped);
                Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
                player.UseTokens(GoldfishTokenType.Food);

                Assert.Equal(43, seat.Life);
                Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
                Assert.True(Assert.Single(player.Board, piece => piece.ResourceToken == GoldfishTokenType.Treasure).Tapped);
                Assert.Equal(0, player.Mana.Treasure);
                Assert.False(player.Mana.Pay(new Cost { Generic = 1 }));
            }
            else if (game.Turn == 2)
            {
                Assert.Equal(0, player.Mana.Treasure);
            }
            else if (game.Turn == 5)
            {
                Assert.Equal(1, player.Mana.Treasure);
                Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
                Assert.DoesNotContain(player.Board, piece => piece.ResourceToken == GoldfishTokenType.Treasure);
            }
        });
    }

    [Fact]
    public void CreateTappedTreasure_AcademyManufactorReplacementsInheritTapState()
    {
        GoldfishCard manufactor = Profile("Academy Manufactor", "Artifact Creature — Assembly-Worker",
            "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3);
        TableGame game = Setup(VendingMachine(), manufactor);
        GoldfishPlayer player = game.Seats[0].Player;

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                player.Resolve(1);
                player.MakeTokens(GoldfishTokenType.Food, 1);
                player.Resolve(2);
                player.Mana.Float(new Mana(ManaColor.Colorless, 2));
                player.UseTokens(GoldfishTokenType.Food);

                Assert.Equal(GoldfishCardStatus.Full, manufactor.ReadingStatus);
                foreach (GoldfishTokenType type in new[] { GoldfishTokenType.Clue, GoldfishTokenType.Food, GoldfishTokenType.Treasure })
                {
                    Assert.True(Assert.Single(player.Board, piece => piece.ResourceToken == type).Tapped);
                }

                Assert.Equal(1, player.TokenCount(GoldfishTokenType.Clue));
                Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
                Assert.Equal(0, player.Mana.Treasure);
                Assert.False(player.TrySacrificeTokens(GoldfishTokenType.Food, 2));
                Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
                Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Food, 1));
                Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
                Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Clue));
                Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
                Assert.All(player.Board.Where(piece => piece.ResourceToken is not null), piece => Assert.True(piece.Tapped));
            }
        });
    }

    [Fact]
    public void SacrificeCost_ThreeTappedFoods_ProducesThreeTappedTreasures()
    {
        TableGame game = Setup(VendingMachine());
        GoldfishPlayer player = game.Seats[0].Player;

        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                player.Resolve(1);
                player.MakeTokens(GoldfishTokenType.Food, 3, tapped: true);

                Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
                Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Food, 3));
                Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Food));
                Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Treasure));
                Assert.Equal(0, player.Mana.Treasure);
            }
        });
    }

    private static TableGame Setup(params GoldfishCard[] cards)
    {
        GoldfishDeck[] decks = Create();
        GoldfishDeck seat = decks[0];
        decks[0] = new GoldfishDeck(seat.Commanders, [.. cards, .. seat.Library.Skip(cards.Length)], []);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }

    private static GoldfishCard VendingMachine() => Profile("Nuka-Cola Vending Machine", "Artifact",
        "{1}, {T}: Create a Food token.\nWhenever you sacrifice a Food, create a tapped Treasure token.", "{3}", 3);

    private static GoldfishCard Profile(string name, string type, string oracle, string cost, int value)
    {
        var card = GoldfishCardProfilerTests.Card(name, type, oracle, cost, value);
        return GoldfishCardProfilerTests.Profile(card).Library.Single(profile => profile.Name == name);
    }
}
