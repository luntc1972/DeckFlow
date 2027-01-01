using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises catalog attempts through the shared scheduler with real costs and responses.</summary>
public sealed class GoldfishStackCatalogTests
{
    [Theory]
    [InlineData(false, 4, 1)]
    [InlineData(false, 3, 0)]
    [InlineData(true, 4, 2)]
    public void Activate_DoubleCounters_SavesManaOnceCombatIsLethal(bool blocked, int life, int spent)
    {
        var creature = Body("Grower", 1, 0) with
        {
            HasHaste = true,
            Effects = [new Effect(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
                { ActivationCost = new Cost { Generic = 1 } }],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [creature, Island, Island]);
        decks[1] = Deck([Blank], [Body("Guard", 1, 0)]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Prepare(seat, 1, 2);
            seat.Player.EnterLand(3);
            Assert.True(seat.Player.Hand.Remove(1));
            seat.Player.Resolve(1, powerCounters: 2);
            var opponent = game.Seats[1];
            opponent.Life = life;
            if (blocked)
            {
                Assert.True(opponent.Player.Hand.Remove(1));
                opponent.Player.Resolve(1);
            }

            seat.Player.Policy.Activate();

            Assert.Equal(spent, seat.Player.Board.Count(p => p.Land && p.Tapped));
            Assert.Equal(2 << spent, seat.Player.Board.Single(p => p.Id == 1).PowerCounters);
        });
    }

    [Theory]
    [InlineData(100, 5)]
    [InlineData(4, 1)]
    public void Activate_SecondDecision_UsesRemainingActivationsUntilEachHitIsLethal(int life, int expected)
    {
        var source = Body("Grower", 1, 0) with
        {
            Effects = [new Effect(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
                { ActivationCost = new Cost() }],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [source]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Assert.True(seat.Player.Hand.Remove(1));
            seat.Player.Resolve(1, powerCounters: 2);
            foreach (var opponent in game.Seats.Where(o => o != seat))
            {
                opponent.Life = life;
            }
            seat.Player.Policy.Activate();
            seat.Player.Policy.Activate();
            Assert.Equal(2 << expected, seat.Player.Board.Single(p => p.Id == 1).PowerCounters);
        });
    }

    [Theory]
    [InlineData(40, 55)]
    [InlineData(19, 40)]
    public void PlayOwnTurn_FoodReward_LimitsSurplusButStillRecoversLife(int life, int expected)
    {
        var source = Body("Reward", 1, 0) with
        {
            Effects = [new Effect(EffectKind.Treasure, Trigger.TokenSacrificed, 1) { TokenType = GoldfishTokenType.Food }],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [source, .. Enumerable.Repeat(Island, 20)]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            seat.Player.Draw(14);
            Assert.True(seat.Player.Hand.Remove(1));
            seat.Player.Resolve(1);
            foreach (int id in seat.Player.Hand.ToArray())
            {
                seat.Player.Hand.Remove(id);
                seat.Player.EnterLand(id);
            }
            seat.Player.MakeTokens(GoldfishTokenType.Food, 10);
            seat.Life = life;
            seat.Player.PlayOwnTurn();
            Assert.Equal(expected, seat.Life);
            Assert.Equal(10 - (expected - life) / 3, seat.Player.ResourceTokenCount(GoldfishTokenType.Food));
        });
    }

    [Fact]
    public void Activate_DoubleCounters_ResolvesEachInvestigationBeforeActivatingAgain()
    {
        var source = Body("Investigator", 1, 0) with
        {
            Effects =
            [
                new Effect(EffectKind.DoubleCreatureCounters, Trigger.Continuous, 1) { ActivationCost = new Cost { Generic = 1 } },
                new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0),
            ],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [source, Island, Island]);
        var observed = new List<int>();
        GoldfishPlayer.Permanent? body = null;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (seat == 0 && body is not null)
                {
                    observed.Add(body.PowerCounters);
                }
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Prepare(seat, 1, 2);
            seat.Player.EnterLand(3);
            Assert.True(seat.Player.Hand.Remove(1));
            seat.Player.Resolve(1);
            body = seat.Player.Board.Single(p => p.Id == 1);
            body.PowerCounters = 1;
            seat.Player.Policy.Activate();
            // The activation and its investigation each give priority before resolving.
            Assert.Equal([1, 2, 2, 4], observed);
            Assert.Equal(4, body.PowerCounters);
            Assert.Equal(3, seat.Player.TokenCount(GoldfishTokenType.Clue));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false, "Shroud")]
    [InlineData(true, false, "Lifelink, protection from mana value 3 or greater")]
    [InlineData(false, false, "This creature can't be the target of nongreen spells or abilities from nongreen sources.")]
    [InlineData(false, false, "Protection from white")]
    [InlineData(true, true, "Protection from black", 7)]
    [InlineData(false, true, "Protection from green", 7)]
    [InlineData(true, true, "Hexproof", 7)]
    [InlineData(true, true, "Hexproof (This creature can't be the target of spells or abilities your opponents control.)", 7)]
    [InlineData(true, false, null, null, "Guard", true)]
    [InlineData(false, true, "", 7, "Walking Ballista")]
    [InlineData(true, true, "", 7, "Walking Ballista")]
    [InlineData(true, true, "", null, "Guard", true, 0)]
    [InlineData(true, true, "", null, "Guard", true, 1)]
    public void Run_RosieAndLonis_RepeatsThenTargetsAnotherCreatureOrDraws(
        bool stack, bool exit, string? ability = null, int? goal = null, string guardName = "Guard", bool gainLife = false, int minimumCharge = 0)
    {
        var lonis = Body("Lonis, Genetics Expert", 1, 0) with
        {
            Effects = [new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0)],
        };
        var rosie = Body("Rosie Cotton of South Lane", 1, 0) with
        {
            CreatureColors = ManaColor.White,
            CreatureSubtypes = ["Halfling", "Peasant"],
            ManaValue = 3,
            IsLegendary = true,
            Effects = [new Effect(EffectKind.OtherCreatureCounter, Trigger.AnyTokenMade, 1)],
        };
        var decks = Create();
        var guard = Body(guardName, 2, 0) with { OracleText = ability ?? "" };
        decks[0] = Deck([Blank], [lonis, rosie, guard]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true, InvestigationCounterGoal = goal }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            for (int id = 1; id <= (exit || ability is not null ? 3 : 2); id++)
            {
                Assert.True(player.Hand.Remove(id));
                player.Resolve(id);
            }

            if (gainLife)
            {
                var reward = Blank with { Effects = [new Effect(EffectKind.LifeGain, Trigger.AnyTokenMade, 1) { MinimumCharge = minimumCharge }] };
                player.Board.Add(new GoldfishPlayer.Permanent(reward, 4, 1, false, false, 0));
            }

            player.MakeTokens(GoldfishTokenType.Food, 1);
            pilot?.PassMainPhase(false);
            Assert.Null(pilot?.StopReason);
            Assert.Equal(!exit, game.Finished);
            if (exit)
            {
                int expected = goal ?? (gainLife && minimumCharge == 0 ? 40 : 256);
                Assert.Equal(expected, player.Board.Single(p => p.Id == 1).PowerCounters);
                Assert.Equal(expected, player.Clues);
                Assert.Equal(1, player.Board.Single(p => p.Id == 3).PowerCounters);
            }
        });

        Assert.True(game.Usable);
        Assert.Equal(!exit, game.ForcedLoopDraw);
        if (!exit)
        {
            Assert.Equal(1, game.Turn);
            Assert.Null(game.Winner);
            Assert.All(game.Seats, seat => Assert.Null(seat.Loss));
        }
    }

    [Fact]
    public void Activate_LargeInvestigationWithTokenCounters_DoesNotDoubleAgain()
    {
        var decks = Create();
        decks[0] = Deck([Blank],
        [
            Body("Investigator", 1, 0) with { Effects = [new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0)] },
            Island,
            Body("Gardener", 1, 0) with { Effects = [new Effect(EffectKind.OtherCreatureCounter, Trigger.AnyTokenMade, 1)] },
            Body("Doubler", 1, 0) with
            {
                Effects = [new Effect(EffectKind.DoubleCreatureCounters, Trigger.Continuous, 1) { ActivationCost = new Cost { Generic = 1 } }],
            },
        ]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: new GoldfishStackPilot { UseCardModels = true });
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                seat.Player.EnterLand(2);
                foreach (int id in new[] { 1, 3, 4 })
                {
                    Assert.True(seat.Player.Hand.Remove(id));
                    seat.Player.Resolve(id);
                }

                var investigator = seat.Player.Board.Single(p => p.Id == 1);
                investigator.PowerCounters = 256;
                seat.Player.Board.Single(p => p.Id == 4).PowerCounters = 1;
                seat.Player.Policy.Activate();
                Assert.Equal(256, investigator.PowerCounters);
            }
        });
    }

    [Fact]
    public void CastNext_LateInTriggerHeavyTurn_LeavesRoomForMandatoryTriggers()
    {
        var listener = Body("Listener", 1, 0) with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.AnyTokenMade, 1)],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [listener, Body("Optional", 1, 0)]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                var player = seat.Player;
                player.Hand.Remove(1);
                player.Resolve(1);
                player.MakeTokens(GoldfishTokenType.Food, 750);
                Assert.Equal(GoldfishCastResult.Hold, player.Policy.CastNext());
                Assert.Contains(2, player.Hand);
                player.MakeTokens(GoldfishTokenType.Food, 250);
                pilot.FinishModelAction();
                Assert.Equal(1040, seat.Life);
                Assert.Equal(0, pilot.RemainingTriggers);
                Assert.Null(pilot.StopReason);
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_CounterPreference_OnlyFavorsActiveInvestigationTriggers(bool active)
    {
        var investigator = Body("Scout", 1, 0) with
        {
            Effects = [new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0) { MinimumCharge = 2 }],
        };
        var source = Body("Guide", 1, 0) with
        {
            Effects = [new Effect(EffectKind.TargetCreatureCounter, Trigger.Landfall, 1)],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [investigator, source, Body("Guard", 5, 0), Land]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = seat.Player;
            for (int id = 1; id <= 3; id++)
            {
                Assert.True(player.Hand.Remove(id));
                player.Resolve(id);
            }
            player.Board.Single(p => p.Id == 1).Charge = active ? 2 : 1;
            Assert.True(player.Hand.Remove(4));
            player.EnterLand(4);
            pilot.PassMainPhase(false);
            Assert.Equal(1, player.Board.Single(p => p.Id == (active ? 1 : 3)).PowerCounters);
            Assert.Equal(active ? 1 : 0, player.Clues);
        });
        Assert.True(ran);
    }

    [Fact]
    public void Run_TokenCountersWithInvestigate_PicksLegalTargetThatBreaksTheLoop()
    {
        var investigate = Body("Investigator", 5, 0) with
        {
            Effects = [new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0)],
        };
        var listener = Body("Gardener", 1, 0) with
        {
            Effects = [new Effect(EffectKind.OtherCreatureCounter, Trigger.AnyTokenMade, 1)],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [investigate, listener, Body("Guard", 2, 0)]);
        var pilot = new GoldfishStackPilot { UseCardModels = true, TriggerLimit = 12 };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                foreach (int id in new[] { 1, 2, 3 })
                {
                    Assert.True(seat.Player.Hand.Remove(id));
                    seat.Player.Resolve(id);
                }
                seat.Player.MakeTokens(GoldfishTokenType.Clue, 1);
                pilot.PassMainPhase(false);
                Assert.Null(pilot.StopReason);
                Assert.Equal(1, seat.Player.Board.Single(p => p.Id == 3).PowerCounters);
            }
        });
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void Run_DiscardAtCleanup_ResolvesTriggerBeforeNextTurn()
    {
        var listener = Body("Listener", 1, 0) with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.OwnCardDiscarded, 1)],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [listener, .. Enumerable.Repeat(Blank, 10)]);
        var pilot = new GoldfishStackPilot { UseCardModels = true, RecordTrace = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        double? life = null;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Assert.True(seat.Player.Hand.Remove(1));
                seat.Player.Resolve(1);
                seat.Player.Draw(2);
                Assert.Equal(8, seat.Player.Hand.Count);
            }
            if (game.Turn == 2)
            {
                life = game.Seats[0].Life;
                Assert.Equal(7, game.Seats[0].Player.Hand.Count);
            }
        });
        Assert.Equal(41d, life);
        Assert.Contains(pilot.Trace, row => row.StartsWith("Trigger ", StringComparison.Ordinal));
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void Run_RemovalDuringBoardCombo_StopsAndCountsOnce()
    {
        var decks = Create();
        decks[0] = Deck([Blank], [Body("Piece", 2, 0)]);
        decks[1] = Deck([Blank], [Interaction("Return target creature to its owner's hand."), Island]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Prepare(game.Seats[1], 1, 2);
            Assert.True(seat.Player.Hand.Remove(1));
            seat.Player.Resolve(1);
            var piece = Assert.Single(seat.Player.Board);
            pilot.QueueTargetedResponse(game.Seats[1], 1, new GoldfishStackPilot.Aim(seat, piece));
            Assert.False(seat.Player.Driver.ResolveComboPieces([], [piece], []));
            Assert.True(piece.Removed);
            Assert.Equal(1, seat.CombosStopped);
        });
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData("Counter target spell unless its controller pays {1}.", false)]
    [InlineData("Counter target spell.", true)]
    public void Run_RemovalTargetsCommander_UsesOnlySupportedCounters(string text, bool countered)
    {
        var removal = Interaction("Return target creature to its owner's hand.");
        var decks = Create();
        decks[0] = Deck([Blank], [removal, Island]);
        decks[1] = Deck([Body("Commander", 2, 0)], [Interaction(text), Island]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        pilot.UseTablePolicy();
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Prepare(seat, 1, 2);
            var owner = game.Seats[1];
            Prepare(owner, 1, 2);
            owner.Player.Resolve(0);
            var commander = owner.Player.Board.Single(p => p.Id == 0);
            var target = new TableRemoval.Target(owner, commander, removal.TableInteraction, seat);
            Assert.Equal(!countered, pilot.CastModel(seat, 1, removal, target: target));
            Assert.Equal(countered ? 1 : 0, owner.CounterspellsUsed);
        });
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    /// <summary>Each piece is paid for once, and only an intact combo wins.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_TwoCatalogPiecesInHand_CountersStopTheAttempt(int counteredPiece)
    {
        var first = Spell("First", 1) with { IsPermanent = true, Types = CardType.Artifact };
        var last = first with { Name = "Last" };
        var decks = Create();
        decks[2] = Deck([Blank], [first, last, Island, Island], new GoldfishCombo([first.Name, last.Name]));
        var counter = counteredPiece == 2
            ? Interaction("Counter target noncreature spell.", cost: "{1}{U}")
            : Interaction("Counter target spell.");
        decks[0] = Deck([Blank], [counter, Island, Island]);
        StackAnswer[] answers = counteredPiece == 1 ? [new StackAnswer(0, 1, 1)] : [];
        var pilot = new GoldfishStackPilot(answers) { UseCardModels = true, RecordTrace = true };
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        // The first-piece response is scripted. The table policy must recognize the winning last piece itself.
        pilot.UseTablePolicy();
        bool attempted = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var answerLand = Prepare(game.Seats[0], 1, 2);
            if (counteredPiece == 2)
            {
                game.Seats[0].Player.EnterLand(3, forceTapped: false);
            }
            if (counteredPiece == 0)
            {
                game.Seats[0].Player.Hand.Clear();
            }
            var caster = seat.Player;
            Prepare(seat, 1, 3);
            caster.EnterLand(4, forceTapped: false);
            caster.Hand.Add(2);

            caster.Policy.CastNext();
            attempted = true;

            int piecesCast = counteredPiece == 1 ? 1 : 2;
            Assert.Equal(1, seat.FirstCatalogComboAttemptTurn);
            Assert.Equal(piecesCast, caster.CardsTakenFromOrigin);
            Assert.Equal(piecesCast, caster.Board.Count(p => p.Land && p.Tapped));
            Assert.Equal(counteredPiece == 1, caster.Hand.Contains(2));
            Assert.DoesNotContain(1, caster.Hand);
            Assert.Equal(counteredPiece != 0, answerLand.Tapped);
            Assert.Equal(counteredPiece == 0 ? 0 : 1, seat.CombosStopped);
            Assert.Equal(seat.CombosStopped, seat.SpellsCountered);
            Assert.Equal(seat.SpellsCountered, game.Seats[0].CounterspellsUsed);
            Assert.Equal(piecesCast + seat.SpellsCountered,
                pilot.Trace.Count(line => line.StartsWith("Commit ", StringComparison.Ordinal)));
            Assert.Equal(piecesCast - seat.SpellsCountered, caster.Board.Count(p => !p.Land));
            if (counteredPiece == 0)
            {
                Assert.Same(seat, game.Winner);
                Assert.Equal(TableLossCause.Combo, game.WinCause);
            }
            else
            {
                Assert.False(game.Finished);
                Assert.Contains($"Complete {counteredPiece} Countered", pilot.Trace);
                Assert.DoesNotContain(caster.Board, p => p.Id == counteredPiece);
            }
        });

        Assert.True(attempted);
        Assert.True(game.Usable);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }
}
