using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Aim = DeckFlow.Core.Goldfish.GoldfishStackPilot.Aim;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishRemovalProfileTests
{
    private const string Exile = "Exile target creature. Its controller gains life equal to its power.";
    private const string Destroy = "Destroy target creature. It can't be regenerated. That creature's controller creates a 3/3 green Frog Lizard creature token.";
    private const string Bounce = "Return target nonland permanent to its owner's hand. If that permanent had mana value 3 or less, proliferate.";
    internal const string Shuffle = "The owner of target permanent shuffles it into their library, then reveals the top card of their library. If it's a permanent card, they put it onto the battlefield.";
    private const string Reminder = " (Choose any number of permanents and/or players, then give each another counter of each kind already there.)";

    [Theory]
    [InlineData("Swords to Plowshares", Exile)]
    [InlineData("Rapid Hybridization", Destroy)]
    [InlineData("Serum Snare", Bounce)]
    [InlineData("Serum Snare", Bounce + Reminder)]
    [InlineData("Chaos Warp", Shuffle)]
    public void Profile_ExactSharedInstruction_BindsOnlyAnEnabledMatchingInstant(string name, string text)
    {
        foreach (string source in new[] { name, "Alternate removal" })
        {
            var original = Read(source, text);
            Assert.NotNull(original.TypedTarget);
            Assert.Equal(TableRemoval.Kind.Targeted, original.TableInteraction.Kind);
            Assert.Equal(GoldfishCardStatus.Full, original.ReadingStatus);
        }
        var rules = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        foreach (var invalid in new[] { Read(name, text, rules), Read(name, text + " Draw a card."), Read(name, text, type: "Sorcery") })
        {
            Assert.Null(invalid.TypedTarget);
            Assert.False(invalid.TableInteraction.IsSupported);
            Assert.False(invalid.IsTargetedRemoval);
        }
    }

    [Fact]
    public void Profile_LocalDisable_DoesNotDisableOtherCardsWithIdenticalWording()
    {
        const string name = "Swords to Plowshares";
        var rules = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        Assert.False(Read(name, Exile, rules).TableInteraction.IsSupported);
        Assert.True(Read("Other removal", Exile, rules).TableInteraction.IsSupported);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Resolve_LateProtection_CreatesTokenOnlyForLegalTargets(bool stack, bool hexproof)
    {
        var card = Read("Destroyer", Destroy);
        TableGame.Seat? owner = null;
        void Protect()
        {
            if (owner is null)
            {
                return;
            }
            if (hexproof)
            {
                TableProtection.Grant(owner.Player);
            }
            else
            {
                Assert.Single(owner.Player.Board).TemporaryIndestructible = true;
            }
            owner = null;
        }

        void Check(TableGame.Seat controller)
        {
            Assert.Equal(hexproof ? 1 : 2, controller.Player.Board.Count);
            Assert.Equal(!hexproof, controller.Player.Board.Any(p => p.Card.CreatureSubtypes.Contains("Frog")));
        }

        if (!stack)
        {
            var game = Scripted();
            owner = game.Seats[1];
            var creature = AddCreature(owner, Creature("Test", 2));
            var target = new TableRemoval.Target(owner, creature, card.TableInteraction, game.Seats[0]);
            Protect();
            target.Resolve();
            Assert.False(creature.Removed);
            Check(game.Seats[1]);
            return;
        }

        Run([card], [Creature("Test", 2)], [], (pilot, seats) =>
        {
            var original = Deploy(seats[1], 1);
            owner = seats[1];
            Assert.Equal(!hexproof, pilot.CastTargeted(seats[0], 1, original));
            Assert.False(original.Permanent!.Removed);
            Check(seats[1]);
        }, _ => Protect());
    }

    [Fact]
    public void Profile_DifferentRemovalInstruction_RetainsGenericBehavior()
    {
        var card = Read("Ordinary exile", "Exile target creature.");
        Assert.True(card.TableInteraction.Exile);
        Assert.Null(card.TypedTarget);
    }

    [Fact]
    public void Load_MismatchedTargetOrRider_RejectsDefinition()
    {
        Assert.Throws<InvalidDataException>(() => Rules(new
        {
            text = Exile,
            type = "instant",
            target = "permanent",
            count = 1,
            action = "exile",
            controllerGains = "power",
        }));
        Assert.Throws<InvalidDataException>(() => Rules(new
        {
            text = Bounce,
            type = "instant",
            target = "nonlandPermanent",
            count = 1,
            action = "bounce",
            proliferateAtMost = 4,
        }));
        Assert.Throws<InvalidDataException>(() => Rules(new
        {
            text = Shuffle,
            type = "instant",
            target = "permanent",
            count = 1,
            action = "shuffle",
            revealTopPermanent = false,
        }));
        Assert.Throws<InvalidDataException>(() => Rules(new
        {
            text = Destroy,
            type = "instant",
            target = "creature",
            count = 1,
            action = "destroy",
            controllerToken = new { power = 4, toughness = 3, color = "green", subtypes = "Frog Lizard", flying = false },
        }));
    }

    [Fact]
    public void Resolve_LocalCopyOfExile_RereadsPowerAndChecksBoardMembership()
    {
        var rules = Rules(new { text = Exile, type = "instant", target = "creature", count = 1, action = "exile", controllerGains = "power" });
        var card = Read("Alternate removal", Exile, rules);
        var game = Scripted();
        var owner = game.Seats[1];
        var creature = AddCreature(owner, Creature("Test", 2));
        var target = new TableRemoval.Target(owner, creature, card.TableInteraction, game.Seats[0]);
        double life = owner.Life;
        creature.TemporaryPower = 4;
        target.Resolve();
        Assert.Equal(life + 6, owner.Life);
        Assert.True(creature.Removed);
        target.Resolve();
        Assert.Equal(life + 6, owner.Life);
    }

    [Theory]
    [InlineData(Exile)]
    [InlineData(Destroy)]
    [InlineData(Bounce)]
    [InlineData(Shuffle)]
    public void CastTargeted_BouncedInResponse_LostTargetPreventsAllRiders(string text)
    {
        var bounce = Read("Unsummon", "Return target creature to its owner's hand.");
        Run([Read("Alternate removal", text)], [Creature("Test", 2)], [bounce], (pilot, seats) =>
        {
            var listener = AddCreature(seats[0], Creature("Listener", 1));
            listener.PowerCounters = 1;
            var original = Deploy(seats[1], 1);
            double life = seats[1].Life;
            seats[2].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            pilot.QueueTargetedResponse(seats[2], 1, original);
            Assert.False(pilot.CastTargeted(seats[0], 1, original));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
            Assert.Contains(1, seats[1].Player.Hand);
            Assert.Empty(seats[1].Player.Board);
            Assert.Equal(life, seats[1].Life);
            Assert.Equal(1, listener.PowerCounters);
        });
    }

    [Fact]
    public void CastTargeted_BlinkInResponse_DoesNotExileTheReturnedCardOrAwardLife()
    {
        var blink = Read("Cloudshift", "Exile target creature you control, then return that card to the battlefield under your control.", cost: "{W}");
        Run([Read("Exile", Exile)], [Creature("Test", 2), blink], [], (pilot, seats) =>
        {
            var original = Deploy(seats[1], 1);
            double life = seats[1].Life;
            seats[1].Player.Mana.Float(new Mana(ManaColor.White, 1));
            pilot.QueueTargetedResponse(seats[1], 2, original);
            Assert.False(pilot.CastTargeted(seats[0], 1, original));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
            var returned = Assert.Single(seats[1].Player.Board);
            Assert.NotSame(original.Permanent, returned);
            Assert.Equal(1, returned.Id);
            Assert.Equal(life, seats[1].Life);
        });
    }

    [Fact]
    public void Cast_ModelRemovalWithBouncedTarget_DoesNotResolveOrApplyRider()
    {
        var response = Read("Unsummon", "Return target creature to its owner's hand.");
        var card = Read("Destroyer", Destroy);
        Run([card], [Creature("Test", 2)], [response], (pilot, seats) =>
        {
            var original = Deploy(seats[1], 1);
            seats[2].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            pilot.QueueTargetedResponse(seats[2], 1, original);
            var target = new TableRemoval.Target(seats[1], original.Permanent, card.TableInteraction, seats[0]);
            Assert.False(seats[0].Player.Cast(1, free: true, target: target));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
            Assert.Equal(1, Assert.Single(seats[0].Player.Graveyard));
            Assert.Empty(seats[1].Player.Board);
        });
    }

    [Fact]
    public void CastTargeted_ExileInResponse_UsesActualCostAndPreventsReplacementToken()
    {
        Run([Read("Destroyer", Destroy)], [Creature("Test", 2)], [Read("Exile", Exile, cost: "{W}")], (pilot, seats) =>
        {
            var original = Deploy(seats[1], 1);
            double life = seats[1].Life;
            seats[2].Player.Mana.Float(new Mana(ManaColor.White, 1));
            pilot.QueueTargetedResponse(seats[2], 1, original);
            Assert.False(pilot.CastTargeted(seats[0], 1, original));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
            Assert.Equal(life + 2, seats[1].Life);
            Assert.Empty(seats[1].Player.Board);
            Assert.Equal(0, seats[2].Player.Mana.Available);
        });
    }

    [Fact]
    public void CastTargeted_OwnPermanentMayBounce_ButNonlandRestrictionRejectsLand()
    {
        var bear = Creature("Test", 2) with { ManaValue = 3 };
        Run([Read("Bounce", Bounce), bear, TableAnswerTestDecks.Island], [], [], (pilot, seats) =>
        {
            var owner = seats[0];
            var original = Deploy(owner, 2);
            Assert.True(owner.Player.Hand.Remove(3));
            owner.Player.EnterLand(3, forceTapped: false);
            var land = new Aim(owner, owner.Player.Board.Single(p => p.Land));
            Assert.False(pilot.CastTargeted(owner, 1, land));
            var listener = AddCreature(owner, Creature("Listener", 1));
            listener.PowerCounters = 1;
            Assert.True(pilot.CastTargeted(owner, 1, original));
            Assert.Contains(2, owner.Player.Hand);
            Assert.Equal(2, listener.PowerCounters);
        });
    }

    [Fact]
    public void CastTargeted_DestroyCreature_CreatesConfiguredTokenForItsController()
    {
        Run([Read("Destroyer", Destroy)], [Creature("Test", 2)], [], (pilot, seats) =>
        {
            var original = Deploy(seats[1], 1);
            Assert.True(pilot.CastTargeted(seats[0], 1, original));
            Assert.True(original.Permanent!.Removed);
            var token = Assert.Single(seats[1].Player.Board);
            Assert.Equal(3, token.Power);
            Assert.Equal(3, token.BaseToughness);
            Assert.Equal(ManaColor.Green, token.Card.CreatureColors);
            Assert.Contains("Lizard", token.Card.CreatureSubtypes);
            Assert.Contains("Frog", token.Card.CreatureSubtypes);
        });
    }

    [Fact]
    public void CastTargeted_ShuffleLandIntoAllPermanentLibrary_PutsRevealedCardIntoPlay()
    {
        GoldfishCard[] library = [TableAnswerTestDecks.Island, .. Enumerable.Repeat(Creature("Replacement", 2), 59)];
        Run([Read("Shuffle", Shuffle)], library, [], (pilot, seats) =>
        {
            var owner = seats[1];
            Assert.True(owner.Player.Hand.Remove(1));
            owner.Player.EnterLand(1, forceTapped: false);
            var original = Assert.Single(owner.Player.Board);
            Assert.True(pilot.CastTargeted(seats[0], 1, new Aim(owner, original)));
            Assert.True(original.Removed);
            Assert.NotSame(original, Assert.Single(owner.Player.Board));
        });
    }

    private static GoldfishCardRules Rules(object targetedSpell) =>
        LocalRules(JsonSerializer.Serialize(new { card = "Alternate removal", note = "Removal profile test.", targetedSpell }));

    internal static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null, string type = "Instant", string cost = "{U}")
    {
        var source = Card(name, type, text, cost, 1);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static Aim Deploy(TableGame.Seat seat, int id)
    {
        Assert.True(seat.Player.Hand.Remove(id));
        seat.Player.Resolve(id);
        return new Aim(seat, Assert.Single(seat.Player.Board));
    }

    private static void Run(GoldfishCard[] active, GoldfishCard[] owner, GoldfishCard[] answers,
        Action<GoldfishStackPilot, TableGame.Seat[]> check, Action<int>? beforePriority = null)
    {
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = beforePriority };
        var game = new TableGame([Deck([Blank], active), Deck([Blank], owner), Deck([Blank], answers), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool played = false;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                check(pilot, game.Seats);
                Assert.Equal(0, pilot.Depth);
                Assert.Equal(0, pilot.LegacyDispatchAttempts);
                played = true;
            }
        });
        Assert.True(played);
    }
}
