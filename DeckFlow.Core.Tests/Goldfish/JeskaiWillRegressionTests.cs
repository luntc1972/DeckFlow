using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class JeskaiWillRegressionTests
{
    /// <summary>The pilot exchanges a small hand for five cards and keeps a hand of five.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(5, false)]
    public void Cast_WillOfTheJeskai_ExchangesOnlySmallHands(int otherCards, bool exchange)
    {
        var player = OpenWithWill(Blank);
        player.Draw(otherCards - 2);
        int[] originalHand = player.Hand.Where(id => id != 1).ToArray();
        int librarySize = player.Library.Length;
        Assert.Contains(1, player.Hand);
        Assert.Equal(otherCards, originalHand.Length);
        Assert.True(librarySize >= 10);
        Assert.Empty(player.Graveyard);
        Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));

        Assert.True(player.Cast(1));

        Assert.Equal(librarySize - (exchange ? 5 : 0), player.Library.Length);
        Assert.Equal(5, player.Hand.Count);
        foreach (int id in originalHand)
        {
            Assert.Equal(exchange, player.Graveyard.Contains(id));
            Assert.Equal(!exchange, player.Hand.Contains(id));
        }
    }

    /// <summary>Leftovers spend mana on a vanilla spell while holding Will when its exchange is unavailable.</summary>
    [Theory]
    [InlineData(5, 5)]
    [InlineData(2, 4)]
    public void Leftovers_KeepWillWhenItsExchangeIsUnavailable(int otherCards, int librarySize)
    {
        const int willId = 1;
        const int vanillaId = 6;
        var player = OpenWithWill(Spell("Vanilla", 1));
        player.Draw(otherCards - 2);
        player.MillFromTop(player.Library.Length - librarySize);
        Assert.Equal(otherCards + 1, player.Hand.Count);
        Assert.Equal(librarySize, player.Library.Length);
        Assert.Equal(0, player.Policy.Score(willId, player.Card(willId)));
        Assert.Equal(0, player.Policy.Score(vanillaId, player.Card(vanillaId)));
        Assert.True(player.Mana.Pay(player.CostToPay(willId, out int tax), tax, spend: false));

        GoldfishLeftovers.Play(player);

        Assert.Contains(willId, player.Hand);
        Assert.DoesNotContain(vanillaId, player.Hand);
    }

    /// <summary>A short library prevents the pilot from casting Will and its forced cast preserves both zones.</summary>
    [Fact]
    public void WillOfTheJeskai_WithFourLibraryCards_DoesNotExchangeHand()
    {
        const int willId = 1;
        var player = OpenWithWill(Blank);
        player.MillFromTop(player.Library.Length - 4);
        int[] originalHand = player.Hand.ToArray();
        int[] library = player.Library.ToArray();
        Assert.Equal(3, originalHand.Length);
        Assert.Contains(willId, originalHand);
        Assert.Equal(4, library.Length);

        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        Assert.Equal(originalHand, player.Hand.ToArray());
        Assert.True(player.Mana.Pay(player.CostToPay(willId, out int tax), tax));
        Assert.True(player.Cast(willId));

        Assert.Equal(originalHand.Where(id => id != willId).ToArray(), player.Hand.ToArray());
        Assert.Equal(library, player.Library.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_OptionalExchange_OnlyAcceptingSeatsReplaceTheirHands(bool stack, bool listen = false)
    {
        const string name = "Fresh start";
        const string line = "Each player may discard their hand and draw three cards.";
        var rules = GoldfishMerchantTests.LocalRules($$"""
            {"card":"{{name}}","note":"Exchange for a bigger hand.","rules":[{"line":"{{line}}",
             "when":"spellResolution","do":[{"action":"exchangeHand","count":3,"choice":"netGain","scope":"eachPlayer"}]}]}
            """);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([
            new DeckFlow.Core.Manabase.DeckCardEntry { Card = Card(name, "Sorcery", line), Quantity = 1 },
        ], rules);
        var spell = Assert.Single(cards);
        var decks = TableTestDecks.Create();
        var observer = Profile(Card("Gleaming Splendor", "Enchantment",
            "Whenever an opponent draws their second card each turn, you create a Treasure token.", "{W}", 1)).Library[0];
        decks[0] = Deck([Blank], [observer]);
        var listener = TableTestDecks.Creature("Witness", 1,
            new GoldfishCard.Effect(GoldfishCard.EffectKind.Draw, GoldfishCard.Trigger.AnyCardDiscarded, 1));
        decks[2] = Deck([Blank], [spell, listener]) with { CardRules = rules };
        decks[3] = Deck([Blank], [listener]);
        Action? observe = null;
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => observe?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [2, 3, 0, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = active.Player;
            var small = game.Seats[3].Player;
            if (listen)
            {
                Assert.True(player.Hand.Remove(2));
                Assert.True(small.Hand.Remove(1));
                player.Resolve(2);
                small.Resolve(1);
            }
            player.Hand.RemoveRange(3, player.Hand.Count - 3);
            small.Hand.RemoveRange(1, small.Hand.Count - 1);
            int old = Assert.Single(small.Hand);
            var full = game.Seats[0].Player;
            Assert.True(full.Hand.Remove(1));
            full.Resolve(1);
            int[] holding = full.Hand.ToArray();
            var shortDeck = game.Seats[1].Player;
            shortDeck.Hand.Clear();
            shortDeck.MillFromTop(shortDeck.Library.Length - 2);
            bool sawBatch = false;
            bool sawOpponentFirst = false;
            observe = () =>
            {
                sawBatch |= pilot?.Depth == 8 && player.Hand.Count == 3 && small.Hand.Count == 3;
                sawOpponentFirst |= pilot?.Depth == 3 && player.Hand.Count == 3 && small.Hand.Count == 6;
            };
            Assert.True(player.Policy.Score(1, spell) > 0);
            Assert.True(player.Cast(1, free: true));
            observe = null;
            Assert.Equal(listen ? 6 : 3, player.Hand.Count);
            Assert.Equal(listen ? 6 : 3, small.Hand.Count);
            Assert.Equal(stack && listen, sawBatch);
            Assert.Equal(stack && listen, sawOpponentFirst);
            Assert.DoesNotContain(old, small.Hand);
            Assert.Equal(holding, full.Hand);
            Assert.Equal(2, full.TokenCount(GoldfishTokenType.Treasure));
            Assert.Empty(shortDeck.Hand);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(4, "eachPlayer", "netGain", "")]
    [InlineData(3, "you", "netGain", "")]
    [InlineData(3, "eachPlayer", "always", "")]
    [InlineData(3, "eachPlayer", "netGain", ", {\"action\":\"proliferate\"}")]
    public void Read_UnsupportedExchange_Rejects(int count, string scope, string choice, string extra)
    {
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules($$"""
            {"card":"Fresh start","note":"Invalid exchange.","rules":[
              {"line":"Each player may discard their hand and draw three cards.","when":"spellResolution",
               "do":[{"action":"exchangeHand","count":{{count}},"choice":"{{choice}}","scope":"{{scope}}"}{{extra}}]}]}
            """));
    }

    [Fact]
    public void Profile_DisabledOptionalExchange_NeverDrawsUnconditionally()
    {
        const string name = "Will of the Jeskai";
        var rules = GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var (_, cards) = GoldfishCardProfiler.ProfileCards([
            new DeckFlow.Core.Manabase.DeckCardEntry
            {
                Card = Card(name, "Sorcery", "• Each player may discard their hand and draw five cards."), Quantity = 1,
            },
        ], rules);
        var disabled = Assert.Single(cards);
        Assert.Empty(disabled.Rules);
        Assert.Empty(disabled.Effects);
    }

    /// <summary>Opens with Will, two other cards, and enough untapped lands to cast Will.</summary>
    private static GoldfishPlayer OpenWithWill(GoldfishCard otherCard)
    {
        var will = Profile(Card("Will of the Jeskai", "Sorcery",
            "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n"
            + "• Each player may discard their hand and draw five cards.\n"
            + "• Each instant and sorcery card in your graveyard gains flashback until end of turn. "
            + "The flashback cost is equal to its mana cost.", "{3}{R}", 4))
            .Library.Single(card => card.Name == "Will of the Jeskai");
        var mountain = Profile(Card("Mountain", "Basic Land — Mountain", "({T}: Add {R}.)") with
        {
            ProducedMana = ["R"],
        })
            .Library.Single(card => card.Name == "Mountain");
        var player = Player(will, mountain, Land, Land, Land, otherCard);
        player.Open();
        for (int id = 2; id <= 5; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }

        return player;
    }
}
