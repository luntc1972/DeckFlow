using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishStackCapabilityTests
{
    private const string Tax = "Whenever an opponent casts a spell, draw a card unless that player pays {3}.";
    private const string PowerTax = "Whenever an opponent casts their first noncreature spell each turn, draw a card unless that player pays {X}, where X is this creature's power.";
    private const string Drain = "Whenever an opponent casts a noncreature spell, that player loses 3 life and you gain 3 life.";
    private const string Ward = "You have hexproof.";
    private const string Shield = "You gain hexproof until end of turn.";

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 0)]
    public void Cast_RenamedFixedTax_ChargesOnlyTheActualCasterOnce(int available, int expectedDraws)
    {
        var source = Listener(Tax, "any", new { action = "drawUnlessPaid", cost = 3, choice = "required" });
        int offers = 0;
        var pilot = new GoldfishStackPilot
        {
            ChooseTaxPayment = (payer, owner, price) =>
            {
                offers++;
                Assert.Equal((0, 1, 3), (payer, owner, price));
                return true;
            },
        };
        Run(pilot, [Body("Test Beast", 2, 5)], [source], (table, active) =>
        {
            var owner = table.Seats[1].Player;
            Deploy(owner);
            owner.Mana.Float(new Mana(ManaColor.Blue, 4));
            active.Player.Mana.Float(new Mana(ManaColor.Blue, available));
            int before = owner.Hand.Count;
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(1, offers);
            Assert.Equal(before + expectedDraws, owner.Hand.Count);
        });
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(0, 2)]
    [InlineData(4, 6)]
    public void Cast_RenamedPowerTax_UsesLiveNonnegativePower(int boost, int expected)
    {
        var source = Listener(PowerTax, "firstNoncreatureEachTurn", new { action = "drawUnlessPaid", cost = "sourcePower", choice = "required" });
        var prices = new List<int>();
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1))
        {
            ChooseTaxPayment = (payer, owner, price) =>
            {
                Assert.Equal((1, 0), (payer, owner));
                prices.Add(price);
                return null;
            },
        };
        Run(pilot, [source, Body("Beast", 2, 5)], [Interaction("Counter target spell.")], (table, active) =>
        {
            Deploy(active.Player);
            Assert.Single(active.Player.Board).TemporaryPower = boost;
            table.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            int before = active.Player.Hand.Count;
            Assert.False(active.Player.Cast(2, free: true));
            Assert.Equal(expected, Assert.Single(prices));
            Assert.Equal(before - 1 + (expected > 0 ? 1 : 0), active.Player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_RenamedDrain_OnlyNoncreatureCasterLosesLife(bool stack)
    {
        var source = Listener(Drain, "noncreature", new { action = "drainCaster", count = 3 });
        var pilot = stack ? new GoldfishStackPilot(new StackAnswer(1, 1, 1)) : null;
        Run(pilot, [source, Body("Beast", 2, 5)], [Interaction("Counter target spell.")], (table, active) =>
        {
            Deploy(active.Player);
            table.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.False(active.Player.Cast(2, free: true));
            Assert.Equal(43, active.Life);
            Assert.Equal(37, table.Seats[1].Life);
            Assert.Equal(40, table.Seats[2].Life);
        });
    }

    [Theory]
    [InlineData("scope")]
    [InlineData("amount")]
    [InlineData("rider")]
    [InlineData("mismatch")]
    public void Validate_MismatchedOrAdditionalInstructions_RejectsRestrictedPilot(string problem)
    {
        var source = Listener(Drain, problem == "scope" ? "any" : "noncreature",
            new { action = "drainCaster", count = problem == "amount" ? 2 : 3 },
            problem == "rider" ? "\nDraw a card." : "");
        if (problem == "mismatch")
        {
            source = source with { OracleText = Tax };
        }
        Assert.Throws<NotSupportedException>(() => Create(new GoldfishStackPilot(), [source], []));
    }

    [Fact]
    public void Profile_QuotedCostRider_CannotAcquireBundledPayment()
    {
        const string study = "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.";
        var stale = Read("Rhystic Study", "Enchantment", study + " \"Draw a card.\"");
        Assert.Empty(stale.Rules);
    }

    [Theory]
    [InlineData("You have hexproof. Draw a card.")]
    [InlineData("You have hexproof. \"Ward {2}\"")]
    [InlineData("You gain hexproof until end of turn.")]
    public void Cast_MismatchedGrant_DoesNotProtectThePlayer(string text)
    {
        Run(new GoldfishStackPilot { UseCardModels = true }, [Read("Shelter", "Enchantment", text)], [],
            (table, active) =>
            {
                Assert.True(active.Player.Cast(1, free: true));
                Assert.True(table.CanShootPlayer(active));
            });
    }

    [Fact]
    public void Cast_PermanentGrantWithRestrictedPilot_RequiresOnlyTheSupportedLine()
    {
        var card = Read("Shelter", "Enchantment", Ward);
        Run(new GoldfishStackPilot(), [card], [], (table, active) =>
        {
            Assert.True(active.Player.Cast(1, free: true));
            Assert.False(table.CanShootPlayer(active));
        });
        var extra = Read("Shelter", "Enchantment", Ward + "\nDraw a card.");
        Assert.Throws<NotSupportedException>(() => Create(new GoldfishStackPilot(), [extra], []));
    }

    [Fact]
    public void Cast_SoloWithoutOpposingCaster_DoesNotInventAPayerOrTrigger()
    {
        var source = Listener(Tax, "any", new { action = "drawUnlessPaid", cost = 3, choice = "required" });
        var game = new GoldfishGame(Deck([Blank], [source]), null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        Deploy(player);
        int before = player.Hand.Count;
        player.Fire(Trigger.OpponentCastsSpell);
        Assert.Equal(before, player.Hand.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_HexproofGrant_BeginsOnResolutionAndExpiresWithItsSourceOrTurn(bool stack, bool temporary)
    {
        var card = Read("Refuge", temporary ? "Instant" : "Enchantment", temporary ? Shield : Ward);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        Run(pilot, [card], [], (table, active) =>
        {
            Assert.True(table.CanShootPlayer(active));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.False(table.CanShootPlayer(active));
            if (!temporary)
            {
                active.Player.Board.Clear();
            }
            else
            {
                active.Player.EndTurnState();
            }
            Assert.True(table.CanShootPlayer(active));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DisabledHexproof_LeavesPlayerTargetable(bool temporary)
    {
        var rules = LocalRules("""{"card":"Refuge","enabled":false}""");
        var card = Read("Refuge", temporary ? "Instant" : "Enchantment", temporary ? Shield : Ward, rules);
        Run(new GoldfishStackPilot { UseCardModels = true }, [card], [], (table, active) =>
        {
            Assert.True(active.Player.Cast(1, free: true));
            Assert.True(table.CanShootPlayer(active));
        }, rules);
    }

    [Theory]
    [InlineData(nameof(GoldfishStackPilot.TurnStep.DeclareAttackers))]
    [InlineData(nameof(GoldfishStackPilot.TurnStep.DeclareBlockers))]
    [InlineData(nameof(GoldfishStackPilot.TurnStep.FirstStrikeDamage))]
    [InlineData(nameof(GoldfishStackPilot.TurnStep.CombatDamage))]
    [InlineData(nameof(GoldfishStackPilot.TurnStep.EndStep))]
    public void PassPriority_CompletingStep_ClearsUnspentManaOnlyAfterAllPass(string step)
    {
        Action<int>? observe = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = position => observe?.Invoke(position) };
        var game = Create(pilot, [], []);
        bool observed = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var rival = game.Seats[1].Player;
            observe = position =>
            {
                if (position == 0)
                {
                    active.Player.Mana.Float(new Mana(ManaColor.Blue, 2));
                }
                if (position == 1)
                {
                    Assert.Equal(2, active.Player.Mana.Available);
                    rival.Mana.Float(new Mana(ManaColor.Green, 1));
                    observed = true;
                }
            };
            Assert.True(pilot.PassPriority(Enum.Parse<GoldfishStackPilot.TurnStep>(step)));
            observe = null;
            Assert.Equal(0, active.Player.Mana.Available);
            Assert.Equal(0, rival.Mana.Available);
        });
        Assert.True(observed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cleanup_ExpiryKillsCreature_OffersPriorityOnlyAfterStateAction(bool weakened)
    {
        var pilot = new GoldfishStackPilot { UseCardModels = true, RecordTrace = true };
        var game = Create(pilot, [Body("Scout", 1, 0) with { Toughness = 1 }], []);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                var p = seat.Player;
                Assert.True(p.Hand.Remove(1));
                p.Resolve(1);
                var piece = Assert.Single(p.Board);
                piece.TemporaryToughness = 1;
                if (weakened)
                {
                    piece.PowerCounters = -1;
                    piece.Power--;
                }
                Assert.Equal(weakened ? 1 : 2, GoldfishEffects.Toughness(p, piece));
            }
        });
        Assert.Equal(weakened ? 1 : 0, pilot.Trace.Count(item => item == "Priority Cleanup"));
    }

    [Fact]
    public void Cleanup_ResponseAddsDamageAndTemporaryEffects_ClearsBothBeforeNextUpkeep()
    {
        var listener = Body("Witness", 2, 0) with
        {
            Toughness = 2,
            Effects =
            [
                new Effect(EffectKind.LifeGain, Trigger.OwnCardDiscarded, 1),
                new Effect(EffectKind.HexproofDuringYourTurn, Trigger.Continuous, 1),
            ],
        };
        Action? duringCleanup = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => duringCleanup?.Invoke() };
        var game = Create(pilot, [listener], []);
        bool acted = false;
        bool checkedNext = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                var p = seat.Player;
                Assert.True(p.Hand.Remove(1));
                p.Resolve(1);
                p.Draw(2);
                duringCleanup = () =>
                {
                    if (pilot.CurrentStep != GoldfishStackPilot.TurnStep.Cleanup)
                    {
                        return;
                    }
                    duringCleanup = null;
                    var piece = Assert.Single(p.Board);
                    Assert.True(p.HasTurnHexproof(piece));
                    pilot.MarkDamage(piece, 1);
                    piece.TemporaryToughness = 1;
                    piece.TemporaryDoubleStrike = true;
                    p.Mana.Float(new Mana(ManaColor.Blue, 1));
                    acted = true;
                };
            }
            if (game.Turn == 2)
            {
                var p = game.Seats[0].Player;
                var piece = Assert.Single(p.Board);
                Assert.True(acted);
                Assert.False(p.HasTurnHexproof(piece));
                Assert.Equal(0, pilot.MarkedDamage(piece));
                Assert.Equal(0, piece.TemporaryToughness);
                Assert.False(piece.TemporaryDoubleStrike);
                Assert.Equal(0, p.Mana.Available);
                checkedNext = true;
            }
        });
        Assert.True(checkedNext);
    }

    [Fact]
    public void Cleanup_GrantDuringDiscardPriority_ExpiresBeforeNextTurn()
    {
        var grant = Read("Refuge", "Instant", Shield);
        var listener = Body("Witness", 1, 0) with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.OwnCardDiscarded, 1)],
        };
        Action? grantDuringCleanup = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => grantDuringCleanup?.Invoke() };
        var game = Create(pilot, [listener, grant], []);
        bool granted = false;
        bool expired = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Assert.True(seat.Player.Hand.Remove(1));
                seat.Player.Resolve(1);
                seat.Player.Draw(2);
                grantDuringCleanup = () =>
                {
                    if (pilot.Depth != 0)
                    {
                        grantDuringCleanup = null;
                        seat.Player.ResolveModeledCopy(2, grant, null, 0, null);
                        granted = !game.CanShootPlayer(seat);
                    }
                };
            }
            if (game.Turn == 2)
            {
                expired = game.CanShootPlayer(game.Seats[0]);
            }
        });
        Assert.True(granted);
        Assert.True(expired);
    }

    [Fact]
    public void Cast_CounteredHexproof_CannotProtectThePlayer()
    {
        var card = Read("Refuge", "Instant", Shield);
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        Run(pilot, [card], [Interaction("Counter target spell.")], (table, active) =>
        {
            table.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.False(active.Player.Cast(1, free: true));
            Assert.True(table.CanShootPlayer(active));
        });
    }

    private static GoldfishCard Listener(string line, string scope, object action, string rider = "")
    {
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = "Keeper",
            note = "Opponent cast trigger.",
            rules = new[] { new { line, when = "opponentCastsSpell", scope, @do = new[] { action } } },
        }));
        return Read("Keeper", "Creature", line + rider, rules);
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var card = Card(name, type, text, "{2}", 2) with { Power = "2", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static void Deploy(GoldfishPlayer player)
    {
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
    }

    private static TableGame Create(GoldfishStackPilot? pilot, GoldfishCard[] first, GoldfishCard[] second, GoldfishCardRules? rules = null) =>
        new([Deck([Blank], first) with { CardRules = rules ?? GoldfishCardRules.Default }, Deck([Blank], second), Deck([Blank], []), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

    private static void Run(GoldfishStackPilot? pilot, GoldfishCard[] first, GoldfishCard[] second,
        Action<TableGame, TableGame.Seat> test, GoldfishCardRules? rules = null)
    {
        var game = Create(pilot, first, second, rules);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                test(game, active);
            }
        });
        Assert.True(ran);
    }
}
