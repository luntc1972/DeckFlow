using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Aim = DeckFlow.Core.Goldfish.GoldfishStackPilot.Aim;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises actual spell targets through a complete priority and resolution sequence.</summary>
public sealed class GoldfishStackTargetTests
{
    private static GoldfishCard Bear => Creature("Bear", 2);
    private static GoldfishCard Island => TableAnswerTestDecks.Island;
    private static GoldfishCard Unsummon => Read("Unsummon", "Instant", "Return target creature to its owner's hand.", "{U}", 1);
    private static GoldfishCard Repulse => Read("Repulse", "Instant", "Return target creature to its owner's hand.\nDraw a card.", "{2}{U}", 3);
    private static GoldfishCard Cloudshift => Read("Cloudshift", "Instant",
        "Exile target creature you control, then return that card to the battlefield under your control.", "{W}", 1);
    private static GoldfishCard Undo => Read("Undo", "Sorcery", "Return two target creatures to their owners' hands.", "{1}{U}{U}", 3);
    private static GoldfishCard IntoTheVoid => Read("Into the Void", "Sorcery",
        "Return up to two target creatures to their owners' hands.", "{3}{U}", 4);
    private static GoldfishCard River => Read("River's Rebuke", "Sorcery",
        "Return all nonland permanents target player controls to their owner's hand.", "{4}{U}{U}", 6);
    private static GoldfishCard Kambal => Read("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
        "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.", "{1}{W}{B}", 3);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastTargeted_RepulseDrawsOnlyWhenCreatureRemainsLegal(bool bounce)
    {
        Run([Pack(Repulse), Pack(Bear), Pack(Unsummon, Island), Pack(Bear)], (pilot, seats) =>
        {
            var original = Deploy(seats[1]);
            var other = Deploy(seats[3]);
            var island = PlayLand(seats[2], 2);
            if (bounce)
            {
                pilot.QueueTargetedResponse(seats[2], 1, original);
                Assert.Equal(1, pilot.UnusedAnswers);
            }

            int before = seats[0].Player.Hand.Count;
            Assert.Equal(!bounce, pilot.CastTargeted(seats[0], 1, original));
            Assert.Equal(bounce ? StackOutcome.AllTargetsIllegal : StackOutcome.Resolved, pilot.RootOutcome);
            Assert.Equal(before - (bounce ? 1 : 0), seats[0].Player.Hand.Count);
            Assert.Equal(1, Assert.Single(seats[0].Player.Graveyard));
            Assert.True(original.Permanent!.Removed);
            Assert.False(other.Permanent!.Removed);
            Assert.Equal(bounce, island.Tapped);
            Assert.Equal(0, pilot.UnusedAnswers);
            if (bounce)
            {
                Assert.Equal(1, Assert.Single(seats[2].Player.Graveyard));
            }
        });
    }

    [Fact]
    public void CastTargeted_UndoResolvesAgainstOnlyRemainingLegalCreature()
    {
        Run([Pack(Undo), Pack(Bear, Cloudshift, Land), Pack(Bear), Pack()], (pilot, seats) =>
        {
            var first = Deploy(seats[1]);
            var second = Deploy(seats[2]);
            var plains = PlayLand(seats[1], 3);
            pilot.QueueTargetedResponse(seats[1], 2, first);

            Assert.True(pilot.CastTargeted(seats[0], 1, first, second));
            Assert.True(plains.Tapped);
            Assert.True(first.Permanent!.Removed);
            Assert.NotSame(first.Permanent, Assert.Single(seats[1].Player.Board, p => p.Creature));
            Assert.DoesNotContain(1, seats[1].Player.Hand);
            Assert.True(second.Permanent!.Removed);
            Assert.Contains(1, seats[2].Player.Hand);
        });
    }

    [Fact]
    public void CastTargeted_BlinkedTriggerSource_KeepsItsTriggerAndEvadesOriginalTarget()
    {
        Run([Pack(Unsummon), Pack(Kambal, Cloudshift, Land), Pack(), Pack()], (pilot, seats) =>
        {
            var first = Deploy(seats[1]);
            PlayLand(seats[1], 3);
            pilot.QueueTargetedResponse(seats[1], 2, first);

            Assert.False(pilot.CastTargeted(seats[0], 1, first));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(2));
            Assert.Equal(38, seats[0].Life);
            Assert.Equal(42, seats[1].Life);
            Assert.True(first.Permanent!.Removed);
            Assert.Equal(1, Assert.Single(seats[1].Player.Board, p => p.Creature).Id);
        });
    }

    [Fact]
    public void CastTargeted_OptionalZeroResolvesButLostChosenTargetDoesNot()
    {
        Run([Pack(IntoTheVoid, IntoTheVoid), Pack(Bear), Pack(Unsummon, Island), Pack()], (pilot, seats) =>
        {
            var first = Deploy(seats[1]);
            Assert.True(pilot.CastTargeted(seats[0], 1));
            Assert.Equal(StackOutcome.Resolved, pilot.RootOutcome);
            PlayLand(seats[2], 2);
            pilot.QueueTargetedResponse(seats[2], 1, first);
            Assert.False(pilot.CastTargeted(seats[0], 2, first));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastTargeted_TargetPlayerLeaves_RechecksBeforeReturningBoard(bool lethal)
    {
        var drain = Creature("Drain", 1, new Effect(EffectKind.OpponentLifeLoss, Trigger.OpponentCastsSpell, 2));
        Run([Pack(River), Pack(Bear, Island), Pack(drain), Pack()], (pilot, seats) =>
        {
            Deploy(seats[1]);
            PlayLand(seats[1], 2);
            Deploy(seats[2]);
            seats[1].Life = lethal ? 2 : 3;

            Assert.Equal(!lethal, pilot.CastTargeted(seats[0], 1, new Aim(seats[1])));
            Assert.Equal(lethal ? StackOutcome.AllTargetsIllegal : StackOutcome.Resolved, pilot.RootOutcome);
            Assert.Equal(lethal, seats[1].Loss is not null);
            Assert.Equal(!lethal, seats[1].Player.Hand.Contains(1));
            Assert.Contains(seats[1].Player.Board, p => p.Land);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastTargeted_PlayerHexproof_ChecksOnAnnouncementAndResolution(bool pending)
    {
        TableGame.Seat? defender = null;
        var ward = TableAnswerTestDecks.Interaction("You have hexproof.", "Enchantment");
        var shield = new GoldfishPlayer.Permanent(ward, -1, 0, false, false, 0);
        var pilot = new GoldfishStackPilot
        {
            BeforePriority = _ =>
            {
                if (pending && defender is not null && !defender.Player.Board.Contains(shield))
                {
                    defender.Player.Board.Add(shield);
                }
            },
        };
        Run([Pack(River), Pack(Bear), Pack(), Pack()], (stack, seats) =>
        {
            var bear = Deploy(seats[1]);
            defender = seats[1];
            if (!pending)
            {
                defender.Player.Board.Add(shield);
            }

            Assert.False(stack.CastTargeted(seats[0], 1, new Aim(defender)));
            Assert.False(bear.Permanent!.Removed);
            Assert.Equal(pending ? 1 : 0, seats[0].Player.SpellsCastThisTurn);
            if (pending)
            {
                Assert.Equal(StackOutcome.AllTargetsIllegal, stack.RootOutcome);
            }
        }, pilot);
    }

    [Fact]
    public void Find_PlayerBounce_IgnoresHexproofPlayersAndRechecksBeforeReturningCards()
    {
        Run([Pack(River), Pack(Bear), Pack(Bear), Pack()], (_, seats) =>
        {
            var first = Deploy(seats[1]);
            var second = Deploy(seats[2]);
            var shield = TableAnswerTestDecks.Interaction("You have hexproof.", "Enchantment");
            seats[1].Player.Board.Add(new GoldfishPlayer.Permanent(shield, -1, 0, false, false, 0));
            var caster = seats[0];
            var target = TableRemoval.Find(caster.Game, caster, River);
            Assert.Same(seats[2], target.Controller);

            seats[2].Player.Board.Add(new GoldfishPlayer.Permanent(shield, -1, 0, false, false, 0));
            target.Resolve();
            Assert.False(first.Permanent!.Removed);
            Assert.False(second.Permanent!.Removed);
            Assert.Null(TableRemoval.Find(caster.Game, caster, River).Controller);
        });
    }

    [Fact]
    public void CastTargeted_DisabledBounce_DoesNotUseStackShortcutForThatName()
    {
        var rules = GoldfishMerchantTests.LocalRules("""{"card":"Unsummon","enabled":false}""");
        var inactive = ProfileTarget("Unsummon", Unsummon.OracleText, rules);
        var active = ProfileTarget("Water trick", Unsummon.OracleText, rules);
        Run([Pack(inactive, active) with { CardRules = rules }, Pack(Bear), Pack(), Pack()], (pilot, seats) =>
        {
            var bear = Deploy(seats[1]);
            Assert.False(pilot.CastTargeted(seats[0], 1, bear));
            Assert.True(pilot.CastTargeted(seats[0], 2, bear));
            Assert.Contains(1, seats[0].Player.Hand);
        }, new GoldfishStackPilot { UseCardModels = true });
    }

    [Fact]
    public void Load_LocalTargetContract_MustMatchPrintedTemplate()
    {
        const string rule = """
            {"card":"Water trick","note":"Return one creature.","targetedSpell":{
              "text":"Return target creature to its owner's hand.","type":"instant",
              "action":"bounce","target":"creature","count":1,"responseColor":"blue"}}
            """;
        var rules = GoldfishMerchantTests.LocalRules(rule);
        var card = ProfileTarget("Water trick", Unsummon.OracleText, rules);
        Run([Pack(card) with { CardRules = rules }, Pack(Bear), Pack(), Pack()], (pilot, seats) =>
        {
            Assert.True(pilot.CastTargeted(seats[0], 1, Deploy(seats[1])));
        });
        Assert.Throws<InvalidDataException>(() => ProfileTarget("Water trick", Unsummon.OracleText + " Draw a card.", rules));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(rule.Replace("blue", "white")));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(rule.Replace("bounce", "blink")));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(rule.Replace(":1,", ":2,")));
    }

    private static GoldfishCard ProfileTarget(string name, string oracle, GoldfishCardRules rules)
    {
        var (_, cards) = GoldfishCardProfiler.ProfileCards(
            [new DeckFlow.Core.Manabase.DeckCardEntry { Card = Card(name, "Instant", oracle, "{U}", 1), Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    [Fact]
    public void CastTargeted_IllegalCountKindOrDuplicate_RejectsBeforeCommit()
    {
        Run([Pack(Undo, Cloudshift), Pack(Bear), Pack(Bear), Pack()], (pilot, seats) =>
        {
            var first = Deploy(seats[1]);
            var second = Deploy(seats[2]);
            Assert.False(pilot.CastTargeted(seats[0], 1, first));
            Assert.False(pilot.CastTargeted(seats[0], 1, first, first));
            Assert.False(pilot.CastTargeted(seats[0], 1, first, new Aim(seats[2])));
            Assert.False(pilot.CastTargeted(seats[0], 2, first));
            Assert.Equal(0, seats[0].Player.SpellsCastThisTurn);
            Assert.True(pilot.CastTargeted(seats[0], 1, first, second));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateGame_ExtraTextOrEffect_RejectsTargetedSpell(bool extraText)
    {
        var card = extraText
            ? Repulse with { OracleText = Repulse.OracleText + "\nYou gain 2 life." }
            : Repulse with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 2)] };
        Assert.Throws<NotSupportedException>(() => Run([Pack(card), Pack(), Pack(), Pack()], (_, _) => { }));
    }

    [Fact]
    public void CastTargeted_IllegalBlinkDoesNotPayOrBlockLaterLegalResponse()
    {
        Run([Pack(Repulse), Pack(Bear), Pack(Cloudshift, Land, Unsummon, Island), Pack()], (pilot, seats) =>
        {
            var first = Deploy(seats[1]);
            var caster = seats[2];
            var plains = PlayLand(caster, 2);
            var island = PlayLand(caster, 4);
            pilot.QueueTargetedResponse(caster, 1, first);
            pilot.QueueTargetedResponse(caster, 3, first);

            Assert.False(pilot.CastTargeted(seats[0], 1, first));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
            Assert.False(plains.Tapped);
            Assert.True(island.Tapped);
            Assert.Contains(1, caster.Player.Hand);
            Assert.Equal(1, caster.Player.SpellsCastThisTurn);
        });
    }

    [Fact]
    public void CastTargeted_ResponseAtActionLimit_KeepsManaAndCard()
    {
        var pilot = new GoldfishStackPilot { ActionLimit = 1 };
        Run([Pack(Repulse), Pack(Bear), Pack(Unsummon, Island), Pack()], (activePilot, seats) =>
        {
            var first = Deploy(seats[1]);
            var island = PlayLand(seats[2], 2);
            activePilot.QueueTargetedResponse(seats[2], 1, first);
            Assert.False(activePilot.CastTargeted(seats[0], 1, first));
            Assert.Equal(StackExit.Stopped, activePilot.Exit);
            Assert.False(island.Tapped);
            Assert.Contains(1, seats[2].Player.Hand);
            Assert.False(first.Permanent!.Removed);
        }, pilot);
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(3, true)]
    public void AdvanceTurnAction_MissingTarget_AllowsLiveAnswerAndPreservesLaterCast(int deferredTarget, bool countersCast)
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(3, 2, deferredTarget), new StackAnswer(3, 1, 1));
        var counter = TableAnswerTestDecks.Interaction("Counter target spell.");
        Run([Pack(Bear), Pack(Bear), Pack(Unsummon, Island), Pack(counter, counter, Island, Island)], (active, seats) =>
        {
            var first = Deploy(seats[1]);
            PlayLand(seats[2], 2);
            PlayLand(seats[3], 3);
            PlayLand(seats[3], 4);
            active.QueueTargetedResponse(seats[2], 1, first);

            active.AdvanceTurnAction(() => seats[0].Player.Draw(1));

            Assert.False(first.Permanent!.Removed);
            Assert.Equal(1, seats[2].SpellsCountered);
            Assert.Equal(1, active.UnusedAnswers);
            Assert.Equal(!countersCast, seats[0].Player.Cast(1, free: true));
            Assert.Equal(countersCast ? 1 : 0, seats[0].SpellsCountered);
            Assert.Equal(0, active.UnusedAnswers);
        }, pilot);
    }

    [Fact]
    public void AdvanceTurnAction_InstantAfterPass_WaitsForAnotherFullRoundOfPasses()
    {
        Run([Pack(), Pack(Bear), Pack(Unsummon, Island), Pack()], (pilot, seats) =>
        {
            var first = Deploy(seats[1]);
            PlayLand(seats[2], 2);
            pilot.QueueTargetedResponse(seats[2], 1, first);

            pilot.AdvanceTurnAction(() => seats[0].Player.Draw(1));

            Assert.True(first.Permanent!.Removed);
            Assert.Equal(StackExit.AllPassed, pilot.Exit);
        });
    }

    [Fact]
    public void Run_PayableCopyAndTargetedSpellWithoutChoices_DoesNotCastEither()
    {
        var copy = Read("Twincast", "Instant", "Copy target instant or sorcery spell. You may choose new targets for the copy.", "{U}{U}", 2);
        var pilot = new GoldfishStackPilot { RecordTrace = true };
        var game = new TableGame([Pack(Island, Island, Unsummon, copy), Pack(), Pack(), Pack()], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

        game.Run(default);

        Assert.Equal(PodRules.TurnLimit, game.Round);
        Assert.DoesNotContain(pilot.Trace, line => line.StartsWith("Commit", StringComparison.Ordinal));
    }

    [Fact]
    public void Cast_ActivePlayerHoldsPriority_CastsTwoInstantsBeforeOpponentCanAct()
    {
        var priority = new List<(int Seat, int Depth)>();
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            RecordTrace = true,
            BeforePriority = seat => priority.Add((seat, pilot.Depth)),
        };
        Run([Pack(Bear, Unsummon, Unsummon, Island, Island), Pack(Bear), Pack(Bear), Pack()], (stack, seats) =>
        {
            var first = Deploy(seats[1]);
            var second = Deploy(seats[2]);
            PlayLand(seats[0], 4);
            PlayLand(seats[0], 5);
            stack.QueueTargetedResponse(seats[0], 2, first);
            stack.QueueTargetedResponse(seats[0], 3, second);

            Assert.True(seats[0].Player.Cast(1, free: true));

            Assert.Equal([(0, 1), (0, 2), (0, 3), (1, 3), (2, 3), (3, 3), (0, 2)], priority.Take(7));
            Assert.Equal(["Complete 3 Resolved", "Complete 2 Resolved", "Complete 1 Resolved"],
                stack.Trace.Where(line => line.StartsWith("Complete", StringComparison.Ordinal)));
            Assert.True(first.Permanent!.Removed);
            Assert.True(second.Permanent!.Removed);
            Assert.Equal(0, stack.UnusedAnswers);
        }, pilot);
    }

    [Fact]
    public void Run_OpponentBouncesAtEndOfMain_ActivePlayerRecastsBeforeCombat()
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool bounced = false;
        bool? replayed = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn != 5)
                {
                    return;
                }
                if (!bounced && seat == 1 && pilot.CurrentStep == GoldfishStackPilot.TurnStep.PrecombatMain)
                {
                    var creature = Assert.Single(game.Seats[0].Player.Board, p => p.Creature);
                    pilot.QueueTargetedResponse(game.Seats[1], 2, new Aim(game.Seats[0], creature));
                    bounced = true;
                }
                if (seat == 0 && pilot.CurrentStep == GoldfishStackPilot.TurnStep.BeginningOfCombat)
                {
                    replayed = game.Seats[0].Player.Board.Any(p => p.Creature && p.Entered == game.Turn);
                }
            },
        };
        game = new TableGame([Pack(Island, TableAnswerTestDecks.Body("Bear", 2, 1)), Pack(Island, Unsummon), Pack(), Pack()],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

        game.Run(default);

        Assert.True(bounced);
        Assert.True(replayed);
        Assert.Equal(0, pilot.UnusedAnswers);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    private static GoldfishCard Read(string name, string type, string line, string cost, int value) =>
        Profile(Card(name, type, line, cost, value)).Library[0];

    private static GoldfishDeck Pack(params GoldfishCard[] cards) => Deck([Blank], cards);

    private static void Run(GoldfishDeck[] decks, Action<GoldfishStackPilot, TableGame.Seat[]> test,
        GoldfishStackPilot? pilot = null)
    {
        pilot ??= new GoldfishStackPilot();
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: pilot);
        bool played = false;
        game.Run(CancellationToken.None, _ =>
        {
            if (game.Turn == 1)
            {
                test(pilot, game.Seats);
                Assert.Equal(0, pilot.Depth);
                Assert.Equal(0, pilot.LegacyDispatchAttempts);
                played = true;
            }
        });
        Assert.True(played);
    }

    private static Aim Deploy(TableGame.Seat seat)
    {
        Assert.True(seat.Player.Hand.Remove(1));
        seat.Player.Resolve(1);
        return new Aim(seat, Assert.Single(seat.Player.Board));
    }

    private static GoldfishPlayer.Permanent PlayLand(TableGame.Seat seat, int id)
    {
        Assert.True(seat.Player.Hand.Remove(id));
        seat.Player.EnterLand(id, forceTapped: false);
        return Assert.Single(seat.Player.Board, p => p.Land && p.Id == id);
    }
}
