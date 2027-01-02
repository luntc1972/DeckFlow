using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Finite Walking Ballista casting and table finishes.</summary>
public sealed class TableWalkingBallistaTests
{
    private static GoldfishCard HexproofLand =>
        GoldfishCardRules.Default.BindSparseRules(Land with { OracleText = "You have hexproof." });

    private static readonly GoldfishCard Ballista = new()
    {
        Name = "Walking Ballista",
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Artifact | CardType.Creature,
        CounterDamage = TableTestDecks.CounterDamage(true),
        CastingCost = new Cost { HasX = true },
        OracleText = "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_ConfiguredCounterDamage_UsesPrintedCostsAndPaidX(bool stack)
    {
        var rules = GoldfishMerchantTests.LocalRules("""
            {"card":"Counter Archer","note":"X counters, one per shot.",
             "counterDamage":{"manaPerX":1,"addCounterCost":2,"damagePerCounter":1}}
            """);
        var card = ProfileOutlet("Counter Archer", "{X}", Ballista.OracleText.Replace("{4}", "{2}"), rules);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [card]) with { CardRules = rules };
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell."), TableAnswerTestDecks.Island]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool checkedBoard = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            var responder = game.Seats[1];
            Assert.True(responder.Player.Hand.Remove(2));
            responder.Player.EnterLand(2, forceTapped: false);
            TableTestDecks.AddCreature(active, TableTestDecks.Creature("Threat", 15));
            Assert.Same(active, game.OpponentWithHighestThreat(responder));
            player.Mana.Float(new Mana(ManaColor.Colorless, 3));
            var cost = player.CostToPay(1, out int tax, out _, 3);
            Assert.Equal(3, cost.Generic);
            Assert.True(player.Mana.Pay(cost, tax));
            // A single X with three counters is below the automatic counterspell threshold.
            Assert.True(player.Cast(1, counterX: 3));
            Assert.Equal(0, responder.CounterspellsUsed);
            var outlet = Assert.Single(player.Board, piece => piece.Id == 1);
            Assert.Equal(3, outlet.PowerCounters);
            player.Mana.Float(new Mana(ManaColor.Colorless, 2));
            active.GrowCounterDamage();
            Assert.Equal(4, outlet.PowerCounters);
            checkedBoard = true;
        });
        Assert.True(checkedBoard);
    }

    [Fact]
    public void Profile_DisabledOrMismatchedCounterDamage_DoesNotOfferShots()
    {
        var disabled = GoldfishMerchantTests.LocalRules("""{"card":"Walking Ballista","enabled":false}""");
        Assert.False(TableGame.IsCounterDamageSource(ProfileOutlet(Ballista.Name, "{X}{X}", Ballista.OracleText, disabled)));
        Assert.False(TableGame.IsCounterDamageSource(ProfileOutlet(Ballista.Name, "{X}", Ballista.OracleText, GoldfishCardRules.Default)));
        Assert.False(TableGame.IsCounterDamageSource(ProfileOutlet(Ballista.Name, "{X}{X}",
            Ballista.OracleText.Replace("1 damage", "2 damage"), GoldfishCardRules.Default)));
    }

    [Fact]
    public void Profile_LocalCounterDamage_RequiresMatchingTextAndCost()
    {
        var rules = GoldfishMerchantTests.LocalRules("""
            {"card":"Counter Archer","note":"X counters, one per shot.",
             "counterDamage":{"manaPerX":2,"addCounterCost":4,"damagePerCounter":1}}
            """);
        Assert.Throws<InvalidDataException>(() => ProfileOutlet("Counter Archer", "{X}", Ballista.OracleText, rules));
        Assert.Throws<InvalidDataException>(() => ProfileOutlet("Counter Archer", "{X}{X}",
            Ballista.OracleText.Replace("{4}", "{3}"), rules));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules("""
            {"card":"Counter Archer","note":"Invalid damage.",
             "counterDamage":{"manaPerX":2,"addCounterCost":4,"damagePerCounter":2}}
            """));
    }

    private static GoldfishCard ProfileOutlet(string name, string cost, string text, GoldfishCardRules rules)
    {
        var card = Card(name, "Artifact Creature — Construct", text, cost, 0) with { Power = "0", Toughness = "0" };
        var (_, cards) = GoldfishCardProfiler.ProfileCards(
            [new DeckFlow.Core.Manabase.DeckCardEntry { Card = card, Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    /// <summary>A paid cast needs two mana for one counter.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Cast_WalkingBallistaPaysForX_EntersWithOneCounter(int mana, bool playable)
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Mana.Float(new Mana(ManaColor.Colorless, mana));
            bool paid = player.Mana.Pay(player.CostToPay(1, out int tax), tax);
            Assert.Equal(playable, paid);
            if (paid)
            {
                Assert.True(player.Cast(1));
                var permanent = Assert.Single(player.Board, item => item.Card == Ballista);
                Assert.Equal(1, permanent.PowerCounters);
            }
        });
    }

    /// <summary>The table pilot casts Ballista for the highest payable X.</summary>
    [Fact]
    public void CastNext_WalkingBallistaUsesSpareMana_EntersWithPaidCounters()
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            if (!player.Hand.Contains(1))
            {
                player.Hand.Add(1);
            }

            player.Mana.Float(new Mana(ManaColor.Colorless, 9));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            var permanent = Assert.Single(player.Board, item => item.Card == Ballista);
            Assert.Equal(4, permanent.PowerCounters);
            Assert.Equal(1, player.Mana.Available);
        });
    }

    /// <summary>The finite finish spends only the counters needed to eliminate all living opponents.</summary>
    [Theory]
    [InlineData(11, true, false, null)]
    [InlineData(12, false, false, null)]
    [InlineData(12, true, true, null)]
    [InlineData(13, true, true, null)]
    [InlineData(12, true, true, "({T}: Add {G}.)")]
    [InlineData(12, true, true, "({T}: Add {G} or {W}.)")]
    [InlineData(12, true, true, "{T}: Add one mana of any color in your commander's color identity.")]
    [InlineData(12, true, true, "{T}: Add {G}, {W}, or {U}.")]
    [InlineData(12, true, false, "{T}: Add {G}, {W}, or {U}.\n{T}: Tap target creature.")]
    [InlineData(12, true, false, "You have hexproof.")]
    public void CheckBoardCombo_FiniteBallista_UsesCurrentCounters(int counters, bool onBoard, bool wins, string? landText)
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var permanent = new GoldfishPlayer.Permanent(Ballista, 1, game.Turn, false, false, counters)
            {
                BaseToughness = 0,
                PowerCounters = counters,
            };
            if (onBoard)
            {
                active.Player.Board.Add(permanent);
            }

            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            if (landText is not null)
            {
                var land = new GoldfishPlayer.Permanent(GoldfishCardRules.Default.BindSparseRules(Land with { OracleText = landText }), 2, game.Turn, true, false, 0);
                game.Seats[1].Player.Board.Add(land);
            }

            active.Player.Policy.CheckBoardCombo();
            Assert.Null(active.FirstCatalogComboAttemptTurn);
            Assert.Equal(wins, game.Seats.Where(seat => seat != active).All(seat => seat.Loss is not null));
            Assert.Equal(wins ? counters - 12 : counters, permanent.PowerCounters);
            if (wins)
            {
                Assert.Equal(counters > 12, active.Player.Board.Contains(permanent));
                Assert.All(game.Seats.Where(seat => seat != active), seat => Assert.Equal(0, seat.Life));
            }
            else
            {
                active.Player.Board.Remove(permanent);
            }
        });

        Assert.Equal(wins, game.Winner == game.Seats[0]);
        Assert.Equal(wins, game.WonByCounterDamage);
        if (wins)
        {
            Assert.Equal(TableLossCause.Drain, game.WinCause);
        }
    }

    /// <summary>The pilot can buy the last counters with spare mana after combat.</summary>
    [Theory]
    [InlineData(11, 3, false)]
    [InlineData(11, 4, true)]
    [InlineData(10, 8, true)]
    public void PlayOwnTurn_BallistaCanBuyLethalCounters_UsesFourManaPerCounter(int counters, int lands, bool wins)
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Hand.Clear();
            int blankIndex = 0;
            while (player.Library[blankIndex] < 3)
            {
                blankIndex++;
            }

            player.SwapLibraryCards(blankIndex, player.Library.Length - 1);
            var ballista = new GoldfishPlayer.Permanent(Ballista, 1, game.Turn, false, false, counters)
            {
                BaseToughness = 0,
                PowerCounters = counters,
            };
            player.Board.Add(ballista);
            for (int land = 0; land < lands; land++)
            {
                player.Board.Add(new GoldfishPlayer.Permanent(Land, 2, 0, true, false, 0));
            }

            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            player.PlayOwnTurn();
            Assert.Equal(wins ? 0 : counters, ballista.PowerCounters);
            Assert.Equal(wins ? 0 : lands, player.Mana.Available);
        });

        Assert.Equal(wins, game.WonByCounterDamage);
        if (wins)
        {
            Assert.Equal(TableLossCause.Drain, game.WinCause);
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true, "configured")]
    [InlineData(true, false, true, "gift")]
    [InlineData(true, false, false, "prevent")]
    [InlineData(false, false, false, "weakened")]
    public void Cast_HexproofSpell_BallistaRespondsBeforeProtectionResolves(bool instant, bool alreadyProtected, bool lethal, string? condition = null)
    {
        var protection = condition == "gift" ? GoldfishCounselResponseTests.GiftSpell() : new GoldfishCard
        {
            Name = "Player protection",
            IsPermanent = !instant,
            Types = instant ? CardType.Instant : CardType.Enchantment,
            OracleText = instant ? "You gain hexproof until end of turn." : "You have hexproof.",
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [protection]);
        var shooterCard = condition == "configured"
            ? ProfileOutlet("Counter Archer", "{X}{X}", Ballista.OracleText, GoldfishMerchantTests.LocalRules("""
                {"card":"Counter Archer","note":"Use counters.",
                 "counterDamage":{"manaPerX":2,"addCounterCost":4,"damagePerCounter":1}}
                """))
            : Ballista;
        decks[1] = Deck([Blank], [shooterCard]);
        var pilot = new GoldfishStackPilot { UseCardModels = true, RecordTrace = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            active.Life = 2;
            if (alreadyProtected)
            {
                active.Player.Board.Add(new GoldfishPlayer.Permanent(HexproofLand, 2, 0, true, false, 0));
            }
            var shooter = game.Seats[1].Player;
            shooter.Hand.Remove(1);
            shooter.Resolve(1, powerCounters: 2);
            if (condition == "prevent")
            {
                active.Player.Board.Add(new GoldfishPlayer.Permanent(
                    Land with { OracleText = "Prevent all damage that would be dealt to you." }, 2, 0, true, false, 0));
            }
            if (condition == "weakened")
            {
                shooter.Board.Single(p => p.Id == 1).TemporaryToughness = -1;
            }
            pilot.CastModel(active, 1, active.Player.Card(1), free: true);

            Assert.Equal(lethal, active.Loss is not null);
            Assert.Equal(lethal ? 0 : 2, active.Life);
            Assert.Equal(lethal, !shooter.Board.Any(p => p.Card.Name == shooterCard.Name));
            Assert.Equal(!lethal && !instant, active.Player.Board.Any(p => p.Card.Name == protection.Name));
            Assert.Equal(lethal ? 2 : 0, pilot.Trace.Count(e => e.StartsWith("Counter shot ")));
            Assert.Null(pilot.StopReason);
        });
    }

    [Theory]
    [InlineData("lethal", true, true)]
    [InlineData("no mana", false, false)]
    [InlineData("low budget", false, false)]
    [InlineData("hexproof", false, false)]
    [InlineData("short", false, false)]
    [InlineData("response", true, false)]
    public void Activate_LargeInvestigation_OnlyDoublesForSupportedBallistaFinish(string scenario, bool pays, bool wins)
    {
        var lonis = TableAnswerTestDecks.Body("Lonis, Genetics Expert", 1, 0) with
        {
            Effects = [new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0)],
        };
        var rosie = TableAnswerTestDecks.Body("Rosie Cotton of South Lane", 1, 0) with
        {
            Effects = [new Effect(EffectKind.OtherCreatureCounter, Trigger.AnyTokenMade, 1)],
        };
        var bill = TableAnswerTestDecks.Body("Bristly Bill, Spine Sower", 1, 0) with
        {
            Effects = [new Effect(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
                { ActivationCost = new Cost { Generic = 1 } }],
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, lonis, rosie, bill, Land]);
        TableGame game = null!;
        var protection = new GoldfishPlayer.Permanent(HexproofLand, 1, 0, true, false, 0);
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            TriggerLimit = scenario == "low budget" ? 256 : 1000,
            BeforePriority = seat =>
            {
                if (scenario == "response" && seat == 1 && game.Seats[0].Player.Clues > 0
                    && !game.Seats[1].Player.Board.Contains(protection))
                {
                    game.Seats[1].Player.Board.Add(protection);
                }
            },
        };
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Hand.Clear();
            player.Resolve(1, powerCounters: 1);
            player.Resolve(2, powerCounters: 256);
            player.Resolve(3);
            player.Resolve(4);
            if (scenario != "no mana")
            {
                player.EnterLand(5);
            }
            if (scenario == "hexproof")
            {
                game.Seats[1].Player.Board.Add(protection);
            }
            if (scenario == "short")
            {
                game.Seats[1].Life = 179;
            }

            player.Policy.Activate();

            Assert.Null(pilot.StopReason);
            Assert.Equal(pays ? 1 : 0, player.Board.Count(p => p.Land && p.Tapped));
            Assert.Equal(pays ? 256 : 0, player.Clues);
            Assert.Equal(wins, game.WonByCounterDamage);
            Assert.Equal(wins, game.Winner == active);
        });
    }

    [Theory]
    [InlineData(11, 22, 3)]
    [InlineData(12, 12, 4)]
    public void PlayOwnTurn_BallistaHasDamageButNoLegalFinish_PreservesMana(int counters, int expected, int mana)
    {
        var doubler = TableAnswerTestDecks.Body("Grower", 1, 0) with
        {
            Effects = [new Effect(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
                { ActivationCost = new Cost { Generic = 1 } }],
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, doubler, Land, Land, Land, Land]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Hand.Clear();
            player.Resolve(1, powerCounters: counters);
            player.Resolve(2, powerCounters: 1);
            for (int id = 3; id <= 6; id++)
            {
                player.EnterLand(id);
            }
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }
            game.Seats[1].Player.Board.Add(new GoldfishPlayer.Permanent(
                HexproofLand, 1, 0, true, false, 0));

            player.PlayOwnTurn();

            Assert.Equal(expected, player.Board.Single(p => p.Id == 1).PowerCounters);
            Assert.Equal(mana, player.Mana.Available);
            Assert.Null(game.Winner);
            Assert.False(game.WonByCounterDamage);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckBoardCombo_SecondBallistaHasEnoughCounters_UsesThatCopy(bool stack)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, Ballista]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            active.Player.Hand.Clear();
            active.Player.Resolve(1, powerCounters: 1);
            active.Player.Resolve(2, powerCounters: 13);
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            active.Player.Policy.CheckBoardCombo();

            Assert.True(game.WonByCounterDamage);
            Assert.All(active.Player.Board, piece => Assert.Equal(1, piece.PowerCounters));
            if (stack)
            {
                Assert.Same(active, game.Winner);
            }
        });
        Assert.Same(game.Seats[0], game.Winner);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GrowCounterDamage_TwoCreatures_AddsToOneThatCanFinish(bool stack, bool largerFirst)
    {
        var listener = TableTestDecks.Creature("Observer", 1, new Effect(EffectKind.Draw, Trigger.Landfall, 1));
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, Ballista, listener]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Hand.Clear();
            player.Resolve(1, powerCounters: largerFirst ? 11 : 1);
            player.Resolve(2, powerCounters: largerFirst ? 1 : 11);
            player.Resolve(3);
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }
            player.Mana.Float(new Mana(ManaColor.Colorless, 4));
            player.Fire(Trigger.Landfall);
            if (stack)
            {
                Assert.Empty(player.Hand);
            }

            active.GrowCounterDamage();

            Assert.Single(player.Hand);
            Assert.True(game.WonByCounterDamage);
            Assert.Equal(1, player.Board.Single(piece => piece.Id == (largerFirst ? 2 : 1)).PowerCounters);
        });
        Assert.Same(game.Seats[0], game.Winner);
    }

    [Fact]
    public void GrowCounterDamage_ReturnInResponse_SpendsManaAndLosesSource()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista]);
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Return target creature to its owner's hand.")]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool checkedActivation = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Hand.Remove(1);
            player.Resolve(1, powerCounters: 1);
            var creature = Assert.Single(player.Board);
            var rival = game.Seats[1];
            rival.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            pilot.QueueTargetedResponse(rival, 1, new(active, creature));
            player.Mana.Float(new Mana(ManaColor.Colorless, 4));

            active.GrowCounterDamage();

            Assert.Equal(0, player.Mana.Available);
            Assert.Contains(1, player.Hand);
            Assert.True(creature.Removed);
            Assert.Equal(1, creature.PowerCounters);
            checkedActivation = true;
        });
        Assert.True(checkedActivation);
    }

    /// <summary>Creates a deterministic Ballista table with the supplied opponent interaction when applicable.</summary>
    private static TableGame CreateGame()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, Land]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
