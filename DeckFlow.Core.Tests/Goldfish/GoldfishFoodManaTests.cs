using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks grouped mana payments against the profiled Cabbage Merchant.</summary>
public sealed class GoldfishFoodManaTests
{
    private static readonly GoldfishCard Merchant = ProfileMerchant(GoldfishCardRules.Default);
    private const GoldfishTokenType Food = GoldfishTokenType.Food;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Available_UntappedFood_CountsOnlyCompletePairs(int count)
    {
        var player = Player(Merchant);
        player.MakeTokens(Food, count);

        Assert.Equal(count / 2, player.Mana.Available);
        Assert.Equal(count, player.TokenCount(Food));
    }

    [Theory]
    [InlineData(ManaColor.White)]
    [InlineData(ManaColor.Blue)]
    [InlineData(ManaColor.Black)]
    [InlineData(ManaColor.Red)]
    [InlineData(ManaColor.Green)]
    public void Pay_TappedMerchant_TapsTwoFoodsUntilNextUntap(ManaColor color)
    {
        var player = Player(Merchant);
        player.Tap(Assert.Single(player.Board));
        player.MakeTokens(Food, 3);

        Assert.True(player.Mana.Pay(Pips(color), spend: false));
        Assert.Equal(3, player.TokenCount(Food));
        Assert.True(player.Mana.Pay(Pips(color)));
        Assert.Equal(3, player.ResourceTokenCount(Food));
        Assert.Equal(1, player.TokenCount(Food));
        Assert.False(player.Mana.Pay(Pips(color)));
        player.StartOwnTurn();
        Assert.True(player.Mana.Pay(Pips(color)));
    }

    [Fact]
    public void Pay_InvalidOrReservedCost_LeavesFoodUntouched()
    {
        var player = Player(Merchant);
        player.MakeTokens(Food, 2);
        player.MakeTokens(GoldfishTokenType.Clue, 1);

        Assert.False(player.Mana.Pay(Pips(ManaColor.Colorless)));
        Assert.False(player.Mana.Pay(Pips(ManaColor.Blue, ManaColor.Red)));
        Assert.False(player.Mana.Pay(Pips(ManaColor.Blue), reserve: Pips(ManaColor.Red)));
        Assert.Equal(2, player.TokenCount(Food));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Red)));
        Assert.False(Assert.Single(player.Board, p => p.ResourceToken == GoldfishTokenType.Clue).Tapped);
    }

    [Fact]
    public void Pay_FourFood_LeavesSecondPairForReservedSpell()
    {
        var player = Player(Merchant);
        player.MakeTokens(Food, 4);
        var answer = Pips(ManaColor.Blue);

        Assert.True(player.Mana.Pay(Pips(ManaColor.Black), reserve: answer));
        Assert.Equal(2, player.TokenCount(Food));
        Assert.True(player.Mana.Pay(answer));
        Assert.Equal(0, player.TokenCount(Food));
        Assert.Equal(4, player.ResourceTokenCount(Food));
    }

    [Fact]
    public void Pay_TappedFood_CannotContributeToPair()
    {
        var player = Player(Merchant);
        player.MakeTokens(Food, 1);
        player.MakeTokens(Food, 1, tapped: true);

        Assert.False(player.Mana.Pay(Pips(ManaColor.Green)));
        Assert.Equal(1, player.TokenCount(Food));
    }

    [Fact]
    public void Pay_FoodArtifactAndFoodToken_TapsBothWithoutSacrifice()
    {
        var ration = Assert.Single(Profile(Card("Ration", "Artifact — Food", "", "{1}", 1)).Library, c => c.Name == "Ration");
        var player = Player(Merchant, ration);
        player.MakeTokens(Food, 1);

        Assert.True(player.Mana.Pay(Pips(ManaColor.Blue)));
        Assert.True(Assert.Single(player.Board, p => p.Card.Name == "Ration").Tapped);
        Assert.Equal(1, player.ResourceTokenCount(Food));
        Assert.Equal(0, player.TokenCount(Food));
    }

    [Theory]
    [InlineData(2, false, 0, true)]
    [InlineData(0, true, 0, true)]
    [InlineData(1, true, 0, false)]
    [InlineData(1, true, 1, true)]
    [InlineData(2, true, 2, true)]
    public void Pay_ConvokeWithTwoFoodCreatures_UsesEachAtMostOnce(int generic, bool red, int tokens, bool payable)
    {
        var ration = Assert.Single(Profile(Card("Ration", "Artifact Creature — Food", "", "{1}", 1) with
        {
            Power = "1",
            Toughness = "1",
        }).Library, c => c.Name == "Ration");
        var player = Player(Merchant, ration, ration);
        player.MakeTokens(Food, tokens);
        player.Tap(Assert.Single(player.Board, p => p.Card == Merchant));
        var cost = (red ? Pips(ManaColor.Red) : new Cost()) with { Generic = generic };

        Assert.Equal(payable, player.Mana.Pay(cost, convoke: true, spend: false));
        Assert.All(player.Board.Where(p => p.Card == ration), p => Assert.False(p.Tapped));
        Assert.Equal(payable, player.Mana.Pay(cost, convoke: true));
        Assert.All(player.Board.Where(p => p.Card == ration), p => Assert.Equal(payable, p.Tapped));
        Assert.Equal(0, player.TokenCount(Food));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pay_ConvokeKeepsNeededColorRegardlessOfBoardOrder(bool greenFirst)
    {
        var ration = Assert.Single(Profile(Card("Ration", "Artifact Creature — Food", "", "{1}", 1) with
        {
            Power = "1",
            Toughness = "1",
        }).Library, c => c.Name == "Ration");
        var green = ration with { CreatureColors = ManaColor.Green };
        var player = greenFirst ? Player(Merchant, green, ration, ration) : Player(Merchant, ration, ration, green);
        player.Tap(Assert.Single(player.Board, p => p.Card == Merchant));

        Assert.False(player.Mana.Pay(Pips(ManaColor.Green, ManaColor.Red, ManaColor.Red), convoke: true));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Green, ManaColor.Red), convoke: true));
        Assert.All(player.Board, p => Assert.True(p.Tapped));
    }

    [Fact]
    public void Pay_RemovedMerchant_LosesManaAbility()
    {
        var player = Player(Merchant);
        var source = Assert.Single(player.Board);
        player.MakeTokens(Food, 2);
        Assert.True(player.Mana.Pay(Pips(ManaColor.Blue), spend: false));

        player.Remove(source);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Blue)));
        Assert.Equal(2, player.TokenCount(Food));
    }

    [Fact]
    public void Pay_DisabledMerchant_DoesNotProvideMana()
    {
        var disabled = LocalRules("""{"card":"The Cabbage Merchant","enabled":false}""");
        var player = Player(ProfileMerchant(disabled));
        player.MakeTokens(Food, 2);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Blue)));
    }

    [Fact]
    public void Pay_JaheiraAndMerchant_CannotSpendSameFoodTwice()
    {
        var player = Player(Merchant, GoldfishJaheiraTests.Jaheira);
        player.MakeTokens(Food, 2);

        Assert.Equal(2, player.Mana.Available);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Red, ManaColor.Green)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Green, ManaColor.Green), spend: false));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Red)));
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void Pay_ArtifactTapGrantAndMerchant_CannotTapThePairForBlueAndRed()
    {
        var grant = Assert.Single(Profile(Card("Artifact mana fixture", "Legendary Creature",
            "Tap an untapped artifact you control: Add {U}.", "{2}{U}{U}", 4)).Library, c => c.Name == "Artifact mana fixture");
        var player = Player(Merchant, grant);
        player.MakeTokens(Food, 2);

        Assert.False(player.Mana.Pay(Pips(ManaColor.Red, ManaColor.Blue)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Blue, ManaColor.Blue), spend: false));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Red)));
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_OnTable_FoodFromOpposingCastsFundsColoredSpell(bool stack)
    {
        var spell = Spell("Test spell", 0) with { Types = CardType.Sorcery };
        var paid = spell with { Name = "Paid spell", CastingCost = Pips(ManaColor.Black) };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Merchant, paid]);
        decks[1] = Deck([Blank], [spell, spell]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);

        bool checkedPayment = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            var rival = game.Seats[1].Player;
            Assert.True(player.Cast(1, free: true));
            Assert.True(rival.Cast(1, free: true));
            Assert.True(rival.Cast(2, free: true));
            Assert.Equal(2, player.TokenCount(Food));
            Assert.True(player.Mana.Pay(paid.CastingCost));
            Assert.True(player.Cast(2));
            Assert.Equal(0, player.TokenCount(Food));
            Assert.Equal(2, player.ResourceTokenCount(Food));
            checkedPayment = true;
        });
        Assert.True(checkedPayment);
    }

    [Theory]
    [InlineData("food", 0)]
    [InlineData("clue", 101)]
    [InlineData("treasure", 1)]
    [InlineData("Food", 2)]
    public void Load_InvalidArtifactManaCost_RejectsRule(string subtype, int count)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {
              "card": "Clue Loom",
              "note": "Invalid mana cost.",
              "rules": [
                { "line": "Tap three untapped Clues you control: Add one mana of any color.", "when": "manaAbility",
                  "do": [{ "action": "tapArtifactsForMana", "subtype": "{{subtype}}", "count": {{count}} }] }
              ]
            }
            """));
        Assert.Contains("rules[0].do[0]", error.Message);
    }

    [Theory]
    [InlineData("Springleaf Drum", false)]
    [InlineData("Springleaf Drum", true)]
    [InlineData("Crew Engine", false)]
    public void Pay_TapWithCreature_PaysBothCostsOnlyWhenEnabled(string name, bool disabled)
    {
        const string line = "{T}, Tap an untapped creature you control: Add one mana of any color.";
        var rules = disabled ? LocalRules($$"""{"card":"{{name}}","enabled":false}""")
            : name == "Springleaf Drum" ? GoldfishCardRules.Default : LocalRules($$"""
                {
                  "card":"{{name}}",
                  "note":"Tap with a creature.",
                  "rules":[{"line":"{{line}}","when":"manaAbility","do":[{"action":"tapWithCreatureForMana"}]}]
                }
                """);
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, "Artifact", line, "{1}", 1), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        var source = deck.Library.Single(card => card.Name == name);
        var player = Player(source, Merchant);
        Assert.False(player.Mana.Pay(Pips(ManaColor.White, ManaColor.Green)));
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        Assert.Equal(!disabled, player.Mana.Pay(Pips(ManaColor.White)));
        Assert.All(player.Board, piece => Assert.Equal(!disabled, piece.Tapped));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Pay_AdditionalTapWithTokenMana_UsesTokenOnceInEitherOrder(bool tokenFirst, bool ready)
    {
        var source = Blank with { Name = "Springleaf Drum", IsPermanent = true, Types = CardType.Artifact };
        var player = Player(source, GoldfishJaheiraTests.Jaheira);
        player.Tap(player.Board.Single(p => p.Card == GoldfishJaheiraTests.Jaheira));
        var token = new GoldfishPlayer.Permanent(TableTestDecks.Creature("Helper", 1) with { HasHaste = ready },
            -1, player.Driver.Turn, false, false, 1);
        player.Board.Add(token);
        Assert.Equal(ready, player.Ready(token));
        if (tokenFirst)
        {
            player.Board.Remove(token);
            player.Board.Insert(0, token);
        }

        Assert.False(player.Mana.Pay(Pips(ManaColor.White, ManaColor.Green)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.White)));
        Assert.True(token.Tapped);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Pay_TwoAdditionalTapSources_NeedDifferentHelpersEvenWithConvoke(int helpers, bool payable)
    {
        var source = Blank with { Name = "Springleaf Drum", IsPermanent = true, Types = CardType.Artifact };
        var player = Player(source, source);
        for (int i = 0; i < helpers; i++)
        {
            GoldfishEffects.CreateToken(player, 1);
        }

        Assert.False(player.Mana.Pay(new Cost { Generic = helpers + 1 }, convoke: true));
        Assert.Equal(payable, player.Mana.Pay(Pips(ManaColor.White, ManaColor.Red)));
        Assert.All(player.Board, p => Assert.Equal(payable, p.Tapped));
    }

    [Fact]
    public void Pay_LocalClueRule_UsesItsOwnSubtypeAndCount()
    {
        const string line = "Tap three untapped Clues you control: Add one mana of any color.";
        var rules = LocalRules($$"""
            {
              "card": "Clue Loom",
              "note": "Test a different subtype and cost.",
              "rules": [
                { "line": "{{line}}", "when": "manaAbility",
                  "do": [{ "action": "tapArtifactsForMana", "subtype": "clue", "count": 3 }] }
              ]
            }
            """);
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card("Clue Loom", "Artifact", line), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        var player = Player(deck.Library.Single(card => card.Name == "Clue Loom"));
        player.MakeTokens(Food, 3);
        player.MakeTokens(GoldfishTokenType.Clue, 2);
        Assert.False(player.Mana.Pay(Pips(ManaColor.White)));
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        Assert.True(player.Mana.Pay(Pips(ManaColor.White)));
        Assert.Equal(3, player.TokenCount(Food));
        // Tapped Clues can still be sacrificed to draw. They cannot pay the tap cost again.
        Assert.All(player.Board.Where(p => p.ResourceToken == GoldfishTokenType.Clue), p => Assert.True(p.Tapped));
        Assert.Equal(3, player.TokenCount(GoldfishTokenType.Clue));
        Assert.False(player.Mana.Pay(Pips(ManaColor.White)));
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
