using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishDiscardTriggerTests
{
    private const string Priest = "Confessor";
    private const string PriestLine = "Whenever a player discards a card, you may gain 1 life.";
    private const string Feast = "Feast of Sanity";
    private const string FeastLine = "Whenever you discard a card, this enchantment deals 1 damage to any target and you gain 1 life.";
    private const string Tiny = "Tinybones, Pocket Nuisance";
    private const string Entry = "When Tinybones enters, each opponent discards a card.";
    private const string Batch = "Whenever a player discards one or more cards, Tinybones deals 1 damage to each opponent.";
    private const string Rogue = "Lira, River Rogue";
    private const string RogueEntry = "When Lira enters, each opponent discards two cards.";
    private const string RogueBatch = "Whenever a player discards one or more cards, Lira deals 2 damage to each opponent.";
    private const string Keeper = "Clinic Keeper";
    private const string KeeperLine = "Whenever a player discards a card, you may gain 2 life.";
    private const string Bell = "Evening Bell";
    private const string BellLine = "Whenever you discard a card, this enchantment deals 3 damage to any target and you gain 2 life.";

    private static string RogueRule => Rule(Rogue,
        new { line = RogueEntry, requires = "creature", when = "enters", kind = "opponentsDiscard", count = 2 },
        new { line = RogueBatch, requires = "creature", when = "discardBatch", kind = "damageOpponents", count = 2 });
    private static string KeeperRule => Rule(Keeper,
        new { line = KeeperLine, requires = "creature", when = "anyCardDiscarded", kind = "gainLife", count = 2, optional = true });
    private static string BellRule => Rule(Bell,
        new { line = BellLine, requires = "enchantment", when = "ownCardDiscarded", kind = "damageAnyTarget", count = 3, gain = 2 });

    private static string Rule(string name, params object[] abilities) =>
        JsonSerializer.Serialize(new { card = name, note = "A discard listener.", abilities });

    [Theory]
    [InlineData(Priest, "Creature", PriestLine)]
    [InlineData(Feast, "Enchantment", FeastLine)]
    [InlineData(Tiny, "Legendary Creature", Entry + "\n" + Batch)]
    public void Profile_DisabledStaleOrWrongType_DoesNotBindDiscardRules(string name, string type, string oracle)
    {
        var rules = GoldfishCardRules.Default;
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        var printed = Read(name, type, oracle, rules);
        Assert.Equal(name == Tiny ? 2 : 1, printed.Effects.Count);
        Assert.Equal(GoldfishCardStatus.Full, printed.ReadingStatus);
        Assert.Empty(Read(name, type, oracle, disabled).Effects);
        Assert.Empty(Read(name, type, oracle + " Draw a card.", rules).Effects);
        Assert.Empty(Read(name, "Artifact", oracle, rules).Effects);
    }

    [Fact]
    public void Load_MismatchedCostsNamesOrEvents_RejectsRule()
    {
        foreach (var rule in new[]
        {
            RogueRule.Replace("When Lira enters", "When Someone enters"),
            RogueRule.Replace("Lira deals", "Other deals"),
            RogueRule.Replace("discardBatch", "anyCardDiscarded"),
            RogueRule.Replace("two cards", "a card"),
            KeeperRule.Replace("\"optional\":true", "\"optional\":false"),
            KeeperRule.Replace("\"count\":2", "\"count\":3"),
            BellRule.Replace("enchantment\",\"when\"", "creature\",\"when\""),
            BellRule.Replace("\"gain\":2", "\"gain\":3"),
            BellRule.Replace("any target", "target opponent"),
        })
        {
            Assert.Throws<InvalidDataException>(() => LocalRules(rule));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Enters_ShortNameAndTwoDiscardedCards_OneBatchPerPlayerButLifeForEveryCard(bool stack)
    {
        var rules = LocalRules(RogueRule);
        var rogue = Read(Rogue, "Legendary Creature", RogueEntry + "\n" + RogueBatch, rules);
        var priest = Read(Priest, "Creature", PriestLine, rules);
        Run([rogue, priest], rules, stack, (game, pilot) =>
        {
            var owner = game.Seats[0].Player;
            Deploy(owner, 2);
            game.Seats[1].Player.Hand.Clear();
            game.Seats[2].Player.Hand.RemoveRange(1, game.Seats[2].Player.Hand.Count - 1);
            int full = game.Seats[3].Player.Hand.Count;
            Assert.True(owner.Hand.Remove(1));
            Act(pilot, () => owner.Resolve(1));
            Assert.Empty(game.Seats[1].Player.Hand);
            Assert.Empty(game.Seats[2].Player.Hand);
            Assert.Equal(full - 2, game.Seats[3].Player.Hand.Count);
            Assert.Equal(43, game.Seats[0].Life);
            Assert.All(game.Seats.Skip(1), opponent => Assert.Equal(36, opponent.Life));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discard_AlternateAnyPlayerListener_GainsLifeForEachCardInEitherHand(bool stack)
    {
        var rules = LocalRules(KeeperRule);
        var keeper = Read(Keeper, "Creature", KeeperLine, rules);
        Run([keeper], rules, stack, (game, pilot) =>
        {
            var owner = game.Seats[0].Player;
            Deploy(owner, 1);
            Act(pilot, () => owner.DiscardCards(2));
            Act(pilot, () => game.Seats[1].Player.DiscardCards(2));
            Assert.Equal(48, game.Seats[0].Life);
            Assert.Equal(8, owner.LifeGainedThisTurn);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discard_SkipsProtectedAndHexproofSeats_AimsOnlyAtLegalOpponent(bool stack)
    {
        var rules = LocalRules(BellRule);
        var bell = Read(Bell, "Enchantment", BellLine, rules);
        Run([bell], rules, stack, (game, pilot) =>
        {
            var owner = game.Seats[0].Player;
            Deploy(owner, 1);
            game.Seats[1].ProtectedUntilUntap = true;
            Hexproof(game.Seats[2]);
            Act(pilot, () => game.Seats[3].Player.DiscardCards(1));
            Assert.All(game.Seats, seat => Assert.Equal(40, seat.Life));
            Act(pilot, () => owner.DiscardCards(1));
            Assert.Equal(42, game.Seats[0].Life);
            Assert.Equal(40, game.Seats[1].Life);
            Assert.Equal(40, game.Seats[2].Life);
            Assert.Equal(37, game.Seats[3].Life);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Discard_NoLegalOpponent_SelfTargetWithHexproofButNeverThroughProtection(bool stack, bool protectedSelf)
    {
        var rules = GoldfishCardRules.Default;
        var feast = Read(Feast, "Enchantment", FeastLine, rules);
        var watcher = Read("Second life", "Enchantment",
            "At the beginning of your end step, draw a card if you've gained 2 or more life this turn.", rules);
        Run([feast, watcher], rules, stack, (game, pilot) =>
        {
            var seat = game.Seats[0];
            var owner = seat.Player;
            Deploy(owner, 1);
            Deploy(owner, 2);
            Hexproof(seat);
            seat.Life = 1;
            seat.ProtectedUntilUntap = protectedSelf;
            foreach (var opponent in game.Seats.Skip(1))
            {
                Hexproof(opponent);
            }
            int hand = owner.Hand.Count;
            Act(pilot, () => owner.DiscardCards(2));
            Assert.Null(seat.Loss);
            Assert.Equal(1, seat.Life);
            Assert.Equal(protectedSelf ? 0 : 2, owner.LifeGainedThisTurn);
            Assert.Equal(hand - 2, owner.Hand.Count);
            Act(pilot, () =>
            {
                owner.QueueTrigger(Trigger.EndStep);
                owner.ResolveTriggers();
            });
            Assert.Equal(hand - (protectedSelf ? 2 : 1), owner.Hand.Count);
            Assert.All(game.Seats.Skip(1), opponent => Assert.Equal(40, opponent.Life));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discard_PilotLocksTarget_RechecksProtectionAndDoesNotRequireSource(bool protect)
    {
        var rules = GoldfishCardRules.Default;
        var feast = Read(Feast, "Enchantment", FeastLine, rules);
        bool responded = false;
        Run([feast], rules, true, (game, pilot) =>
        {
            var owner = game.Seats[0].Player;
            Deploy(owner, 1);
            game.Seats[2].ProtectedUntilUntap = true;
            game.Seats[3].ProtectedUntilUntap = true;
            Act(pilot, () => owner.DiscardCards(1));
            Assert.True(responded);
            Assert.Equal(protect ? 40 : 41, game.Seats[0].Life);
            Assert.Equal(protect ? 40 : 39, game.Seats[1].Life);
            Assert.Equal(40, game.Seats[2].Life);
        }, respond: (game, pilot) =>
        {
            if (responded || pilot.Depth != 1)
            {
                return;
            }
            responded = true;
            var player = game.Seats[0].Player;
            player.Remove(Assert.Single(player.Board));
            if (protect)
            {
                Hexproof(game.Seats[1]);
                game.Seats[2].ProtectedUntilUntap = false;
            }
        });
    }

    [Fact]
    public void Discard_PilotPlacesActivePlayersTriggersFirst_NonactiveGainResolvesBeforeDamage()
    {
        var rules = GoldfishCardRules.Default;
        var feast = Read(Feast, "Enchantment", FeastLine, rules);
        var priest = Read(Priest, "Creature", PriestLine, rules);
        Run([feast], rules, true, (game, pilot) =>
        {
            var owner = game.Seats[0].Player;
            Deploy(owner, 1);
            Deploy(game.Seats[1].Player, 1);
            game.Seats[2].ProtectedUntilUntap = true;
            game.Seats[3].ProtectedUntilUntap = true;
            Act(pilot, () => owner.DiscardCards(1));
            Assert.Equal(new[] { "Life seat=1 amount=1", "Life seat=1 amount=-1", "Life seat=0 amount=1" },
                pilot!.Trace.Where(line => line.StartsWith("Life ", StringComparison.Ordinal)));
            Assert.Equal(40, game.Seats[1].Life);
            Assert.Equal(41, game.Seats[0].Life);
        }, listener: priest);
    }

    [Fact]
    public void Discard_SoloTwoTriggers_NoRetargetAfterFirstEliminatesRival()
    {
        var rules = GoldfishCardRules.Default;
        var feast = Read(Feast, "Enchantment", FeastLine, rules);
        var deck = Deck([Blank], [feast, Blank, Blank]) with { CardRules = rules };
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();
        Deploy(player, 1);
        game.Rivals[0].Life = 1;
        double before = player.Driver.Life;
        var rest = game.Rivals.Skip(1).Select(rival => rival.Life).ToArray();
        player.DiscardCards(2);
        Assert.False(game.Rivals[0].Alive);
        Assert.Equal(rest, game.Rivals.Skip(1).Select(rival => rival.Life));
        Assert.Equal(before + 1, player.Driver.Life);
    }

    private static void Act(GoldfishStackPilot? pilot, Action action)
    {
        if (pilot is null)
        {
            action();
        }
        else
        {
            pilot.AdvanceTurnAction(action);
        }
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        var card = player.Card(id);
        player.Board.Add(new GoldfishPlayer.Permanent(card, id, -1, false, false, card.Power));
    }

    private static void Hexproof(TableGame.Seat seat)
    {
        var ward = Read("Guardian", "Creature", "You have hexproof.", GoldfishCardRules.Default);
        seat.Player.Board.Add(new GoldfishPlayer.Permanent(ward, -1, -1, false, false, 1));
    }

    private static GoldfishCard Read(string name, string type, string line, GoldfishCardRules rules)
    {
        var source = Card(name, type, line, "{2}", 2);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard[] cards, GoldfishCardRules rules, bool stack, Action<TableGame, GoldfishStackPilot?> test,
        GoldfishCard? listener = null, Action<TableGame, GoldfishStackPilot>? respond = null)
    {
        var owner = Deck([Blank], cards) with { CardRules = rules };
        var other = Deck([Blank], listener is null ? [] : [listener]) with { CardRules = rules };
        GoldfishStackPilot? pilot = null;
        TableGame game = null!;
        bool active = false;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            RecordTrace = true,
            BeforePriority = _ =>
            {
                if (active)
                {
                    respond?.Invoke(game, pilot!);
                }
            },
        } : null;
        game = new TableGame([owner, other, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                active = true;
                test(game, pilot);
                active = false;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
