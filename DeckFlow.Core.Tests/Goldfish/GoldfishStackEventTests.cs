using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises abilities that cause events during resolution at a scripted table.</summary>
public sealed class GoldfishStackEventTests
{
    private static GoldfishCard Archivist => Profile(Card("Archivist of Oghma", "Creature — Halfling Cleric",
        "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2)).Library[0];

    private static GoldfishCard Sheoldred => Profile(Card("Sheoldred, the Apocalypse", "Legendary Creature — Phyrexian Praetor",
        "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life.",
        "{2}{B}{B}", 4) with
    { Power = "4", Toughness = "5" }).Library[0];

    private static GoldfishCard Reader => Creature("Reader", 2) with
    {
        Rules = [new GoldfishCardRule("When Reader enters, draw a card and gain 1 life.", GoldfishRuleEvent.Enters, null,
        [
            new GoldfishRuleAction(GoldfishOperation.Draw, Count: 1) { Effect = new Effect(EffectKind.Draw, Trigger.Resolution, 1) },
            new GoldfishRuleAction(GoldfishOperation.GainLife, Count: 1) { Effect = new Effect(EffectKind.LifeGain, Trigger.Resolution, 1) },
        ])],
    };

    [Fact]
    public void Cast_DrawAndGain_FinishesBothBeforeSheoldred()
    {
        Run([Reader], [Sheoldred], (active, rival, pilot) =>
        {
            active.Life = 2;
            Deploy(rival, 1);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(1, active.Life);
            Assert.Null(active.Loss);
            Assert.Equal(7, active.Player.Hand.Count);
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(3));
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Cast_DrawTriggersSheoldred_UsesExactlyTwoTriggerSlots(int limit, bool completes)
    {
        Run([Reader], [Sheoldred], (active, rival, pilot) =>
        {
            Deploy(rival, 1);
            Assert.Equal(completes, active.Player.Cast(1, free: true));
            Assert.Equal(completes ? null : "Trigger limit", pilot.StopReason);
            Assert.Equal(limit, pilot.Trace.Count(line => line.StartsWith("Trigger ", StringComparison.Ordinal)));
            Assert.Equal(completes ? 39 : 41, active.Life);
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        }, triggerLimit: limit);
    }

    [Fact]
    public void Cast_EmptyDraw_FinishesGainThenLosesAtCheckpoint()
    {
        Run([Reader], [], (active, _, pilot) =>
        {
            while (active.Player.Library.Length > 0)
            {
                active.Player.SetAside(0);
            }
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(41, active.Life);
            Assert.Equal(TableLossCause.EmptyLibrary, active.Loss?.Cause);
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(2));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_SeriemaSearch_ArchivistDrawsBeforeLethalGainTrigger(bool match)
    {
        var payoff = Creature("Payoff", 1, new Effect(EffectKind.OpponentLifeLoss, Trigger.LifeGained, 40));
        GoldfishCard[] cards = [SpockCardModelTests.Seriema, Blank, Blank, Blank, Blank, Blank, Blank,
            match ? Creature("Legend", 2) with { IsLegendary = true } : Blank];
        Run(cards, [Archivist, payoff], (active, rival, pilot) =>
        {
            Deploy(rival, 1);
            Deploy(rival, 2);
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(match ? 7 : 6, active.Player.Hand.Count);
            Assert.Equal(6, rival.Player.Hand.Count);
            Assert.Equal(41, rival.Life);
            Assert.Same(rival, active.Game.Winner);
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(4));
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
    }

    [Fact]
    public void Cast_SearchWatcherWithUnboundKeyword_RejectsBeforePlay()
    {
        var slow = Archivist with { IsInstantSpeed = false };
        Assert.Throws<NotSupportedException>(() => Run([Reader], [slow], (_, _, _) => { }));
        var fakeTier = Archivist with
        {
            Station = new([4], 4),
            HasFlying = true,
            OracleText = Archivist.OracleText + "\nFor each creature you control 4+ | Flying",
        };
        Assert.Throws<NotSupportedException>(() => Run([Reader], [fakeTier], (_, _, _) => { }));
        var valid = fakeTier with { OracleText = Archivist.OracleText + "\n4+ | Flying" };
        Run([Reader], [valid], (_, _, _) => { });
    }

    [Fact]
    public void Cast_SearchWatcherWithUnsupportedLine_RejectsBeforePlay()
    {
        var card = Archivist with { OracleText = Archivist.OracleText + "\nWhenever another creature dies, draw a card." };
        Assert.Throws<NotSupportedException>(() => Run([Reader], [card], (_, _, _) => { }));
    }

    [Fact]
    public void Cast_EntryTriggersAndSecondDraw_UseSeparateFrames()
    {
        var attendant = Profile(Card("Soul's Attendant", "Creature — Human Cleric",
            "Whenever another creature enters, you may gain 1 life.", "{W}", 1)).Library[0];
        var observer = Profile(Card("Gleaming Splendor", "Enchantment",
            "Whenever an opponent draws their second card each turn, you create a Treasure token.", "{W}", 1)).Library[0];
        Run([Reader, Reader], [attendant, observer], (active, rival, pilot) =>
        {
            Deploy(rival, 1);
            Deploy(rival, 2);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(41, rival.Life);
            Assert.Equal(0, rival.Player.TokenCount(GoldfishTokenType.Treasure));
            Assert.True(active.Player.Cast(2, free: true));
            Assert.Equal(42, rival.Life);
            Assert.Equal(1, rival.Player.TokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(5, pilot.Trace.Count(line => line.StartsWith("Trigger ", StringComparison.Ordinal)));
        });
    }

    [Fact]
    public void Cast_UncounterableSpell_PaidCounterResolvesWithoutRemovingTarget()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1));
        var protectedSpell = TableCounterspell.WithCounterProtection(Creature("Protected", 2));
        var decks = new[] { Deck([Blank], [protectedSpell]),
            Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell."), TableAnswerTestDecks.Island]),
            Deck([Blank], []), Deck([Blank], []) };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                var rival = game.Seats[1];
                Assert.True(rival.Player.Hand.Remove(2));
                rival.Player.EnterLand(2, forceTapped: false);
                Assert.True(seat.Player.Cast(1, free: true));
                Assert.Equal(0, seat.SpellsCountered);
                Assert.Equal(1, rival.CounterspellsUsed);
                Assert.Equal(StackOutcome.Resolved, pilot.Outcome(2));
                Assert.Equal(1, pilot.EntryCount);
            }
        });
        Assert.Equal(0, pilot.UnusedAnswers);
    }

    [Fact]
    public void Cast_UrzaWithGandalfAndAttendant_TwoConstructsAndSixLife()
    {
        var urza = Creature("Urza, Lord High Artificer", 1) with { IsLegendary = true };
        var gandalf = GoldfishStaticGrantTests.EntrySource;
        var attendant = Profile(Card("Soul's Attendant", "Creature — Human Cleric",
            "Whenever another creature enters, you may gain 1 life.", "{W}", 1)).Library[0];
        Run([urza, gandalf, attendant], [], (active, _, pilot) =>
        {
            Deploy(active, 2);
            Deploy(active, 3);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(2, active.Player.Board.Count(source => source.Card.Name == "Construct"));
            Assert.Equal(5, active.Player.Board.Count);
            Assert.Equal(46, active.Life);
            Assert.Equal(8, pilot.Trace.Count(line => line.StartsWith("Trigger ", StringComparison.Ordinal)));
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
    }

    [Fact]
    public void Cast_SparseConstructRule_RequiresOnlyTheSupportedEntryAction()
    {
        var token = new GoldfishRuleAction(GoldfishOperation.CreateToken) { Token = GoldfishScalingToken.All["construct"] };
        var entry = new GoldfishCardRule("When this creature enters, create a Construct.", GoldfishRuleEvent.Enters, null, [token]);
        var maker = Creature("Clockwork Maker", 1) with { IsLegendary = true, Rules = [entry] };
        Run([maker], [], (active, _, pilot) =>
        {
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Single(active.Player.Board, source => source.Card.Name == "Construct");
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
        var modified = maker with { Rules = [entry with { MinimumCharge = 1 }] };
        Assert.Throws<NotSupportedException>(() => Run([modified], [], (_, _, _) => { }));
    }

    private static void Run(GoldfishCard[] cards, GoldfishCard[] opposing,
        Action<TableGame.Seat, TableGame.Seat, GoldfishStackPilot> test, int triggerLimit = GoldfishTriggerQueue.Limit)
    {
        var pilot = new GoldfishStackPilot { RecordTrace = true, TriggerLimit = triggerLimit };
        var decks = new[] { Deck([Blank], cards), Deck([Blank], opposing), Deck([Blank], []), Deck([Blank], []) };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                test(seat, game.Seats[1], pilot);
                ran = true;
            }
        });
        Assert.True(ran);
    }

    private static void Deploy(TableGame.Seat seat, int id)
    {
        Assert.True(seat.Player.Hand.Remove(id));
        seat.Player.Resolve(id);
    }
}
