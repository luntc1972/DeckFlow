using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLoyaltyTests
{
    private static readonly GoldfishCard Instant = Spell("Test instant", 0) with { Types = CardType.Instant };
    private const string Walker = "Legendary Planeswalker";
    private const string Ral = "Ral, Crackling Wit";
    private const string Torch = "Chandra, Torch of Defiance";
    private const string Chill = "Chandra, Chill of Compliance";
    private const string TriggerText = "Whenever you cast a noncreature spell, put a loyalty counter on Ral.";
    private const string RalText = TriggerText
        + "\n+1: Create a 1/1 blue and red Otter creature token with prowess."
        + "\n−3: Draw three cards, then discard two cards."
        + "\n−10: Draw three cards. You get an emblem with \"Instant and sorcery spells you cast have storm.\"";
    private const string TorchText = "+1: Add {R}{R}."
        + "\n−7: You get an emblem with \"Whenever you cast a spell, this emblem deals 5 damage to any target.\"";
    private const string ChillText = "+1: Surveil 1. If you put a noncreature, nonland card into your graveyard this way, put that card into your hand."
        + "\n−6: You get an emblem with \"Whenever you cast a spell, draw a card.\"";
    private const string Local = """
        {"card":"Visitor","note":"Test a new source.","loyalty":[
          {"cost":2,"line":"+2: Add {U}{U}{U}.","action":"addMana","color":"blue","count":3}
        ]}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_NewSource_OnlyChargesLoyaltyOnce(bool stack)
    {
        Play(Read("Visitor", Walker, "+2: Add {U}{U}{U}.", GoldfishMerchantTests.LocalRules(Local)), stack, (player, source) =>
        {
            int mana = player.Mana.Available;
            player.ActivateCardModels();
            player.ActivateCardModels();
            Assert.Equal(6, source.LoyaltyCounters);
            Assert.Equal(mana + 3, player.Mana.Available);
            Assert.True(player.Mana.Pay(GoldfishCostParser.Parse("{U}{U}{U}")));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_NameOnlyWalker_DoesNotAcquireUnprintedTrigger(bool stack)
    {
        Play(Read(Ral, Walker, ""), stack, (player, source) =>
        {
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(4, source.LoyaltyCounters);
            Assert.Empty(source.Card.Rules);
        });
    }

    [Theory]
    [InlineData(Ral, RalText)]
    [InlineData(Torch, TorchText)]
    [InlineData(Chill, ChillText)]
    public void Activate_DisabledOrSparse_LoyaltyIsInert(string name, string text)
    {
        var disabled = GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        foreach (var card in new[] { Read(name, Walker, text, disabled), Read(name, Walker, name == Ral ? TriggerText : "") })
        {
            Play(card, false, (player, source) =>
            {
                player.ActivateCardModels();
                Assert.Equal(4, source.LoyaltyCounters);
                Assert.Single(player.Board);
            });
        }
    }

    [Theory]
    [InlineData(false, 4, 4, 5, 0)]
    [InlineData(true, 3, 3, 4, 0)]
    [InlineData(false, 4, 3, 1, 1)]
    [InlineData(true, 4, 3, 1, 1)]
    [InlineData(true, 10, 3, 0, 3)]
    public void Activate_OrderedChoices_RespectLoyaltyAndHandSize(bool stack, int initial, int hand, int expected, int gained)
    {
        var card = Read(Ral, Walker, RalText);
        Assert.Single(card.Rules);
        Play(card, stack, (player, source) =>
        {
            source.LoyaltyCounters = initial;
            while (player.Hand.Count > hand)
            {
                player.Hand.RemoveAt(player.Hand.Count - 1);
            }
            player.ActivateCardModels();
            Assert.Equal(expected, source.LoyaltyCounters);
            Assert.Equal(hand + gained, player.Hand.Count);
            Assert.Equal(expected == 0, source.Removed);
            Assert.Equal(gained == 0 ? 1 : 0, player.Board.Count(p => p.Card.CreatureSubtypes.Contains("Otter")));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_ManaOrSurveil_UsesChosenMode(bool stack)
    {
        Play(Read(Torch, Walker, TorchText), stack, (player, source) =>
        {
            player.ActivateCardModels();
            Assert.Equal(5, source.LoyaltyCounters);
            Assert.True(player.Mana.Pay(GoldfishCostParser.Parse("{R}{R}")));
        });
        Play(Read(Chill, Walker, ChillText), stack, (player, source) =>
        {
            int id = player.TopCard;
            player.ActivateCardModels();
            Assert.Equal(5, source.LoyaltyCounters);
            Assert.Contains(id, player.Hand);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_UltimateAtZeroRemaining_EmblemWorksAfterSourceLeaves(bool stack)
    {
        Play(Read(Chill, Walker, ChillText), stack, (player, source) =>
        {
            source.LoyaltyCounters = 6;
            player.ActivateCardModels();
            Assert.True(source.Removed);
            int before = player.Library.Length;
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(before - 1, player.Library.Length);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_DamageEmblem_OneTargetForEachSubsequentCast(bool stack)
    {
        Play(Read(Torch, Walker, TorchText), stack, (player, source) =>
        {
            var game = ((TableGame.Seat)player.Driver).Game;
            double damage = game.Seats.Sum(seat => seat.Player.Driver.Life);
            source.LoyaltyCounters = 7;
            player.ActivateCardModels();
            Assert.True(source.Removed);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(5, damage - game.Seats.Sum(seat => seat.Player.Driver.Life));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_StormEmblem_PrintedInstantCopiesOnceForEarlierCast(bool stack)
    {
        Play(Read(Ral, Walker, RalText), stack, (player, source) =>
        {
            source.LoyaltyCounters = 10;
            player.ActivateCardModels();
            int before = player.Library.Length;
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(2, before - player.Library.Length);
        }, nextSpell: Instant with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] });
    }

    [Fact]
    public void Activate_OnStack_RespondAfterPaymentBeforeManaIsAdded()
    {
        Action? respond = null;
        Play(Read(Torch, Walker, TorchText), true, (player, source) =>
        {
            int before = player.Mana.Available;
            respond = () =>
            {
                if (source.LoyaltyCounters != 5)
                {
                    return;
                }
                respond = null;
                Assert.Equal(before, player.Mana.Available);
                player.RemoveFromBoard(source);
            };
            player.ActivateCardModels();
            Assert.Null(respond);
            Assert.Equal(before + 2, player.Mana.Available);
        }, () => respond?.Invoke());
    }

    [Theory]
    [InlineData("cost\":2", "cost\":1")]
    [InlineData("addMana", "changeMana")]
    [InlineData("count\":3", "count\":0")]
    [InlineData("count\":3", "count\":2")]
    [InlineData("blue", "red")]
    public void Read_InvalidMode_RejectsDocument(string from, string to) =>
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(Local.Replace(from, to)));

    [Theory]
    [InlineData("Creature", "+2: Add {U}{U}{U}.")]
    [InlineData(Walker, "+2: Add {U}{U}.")]
    public void Profile_WrongPrintedSource_RejectsLocalMode(string type, string line) =>
        Assert.Throws<InvalidDataException>(() => Read("Visitor", type, line, GoldfishMerchantTests.LocalRules(Local)));

    private static void Play(GoldfishCard card, bool stack, Action<GoldfishPlayer, GoldfishPlayer.Permanent> check, Action? priority = null,
        GoldfishCard? nextSpell = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [card, nextSpell ?? Instant, .. Enumerable.Repeat(Instant, 16)]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => priority?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                var player = active.Player;
                Assert.True(player.Cast(1, free: true));
                check(player, Assert.Single(player.Board));
                Assert.Null(pilot?.StopReason);
            }
        });
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text, "{R}", 1) with
        {
            Power = "2",
            Toughness = "2",
            Loyalty = type.Contains("Planeswalker") ? "4" : null,
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == name);
    }
}
