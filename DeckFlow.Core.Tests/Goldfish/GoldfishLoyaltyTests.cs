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
    private const string StormReminder = " (Whenever you cast an instant or sorcery spell, copy it for each spell cast before it this turn.)";
    private const string TorchText = "+1: Add {R}{R}."
        + "\n−7: You get an emblem with \"Whenever you cast a spell, this emblem deals 5 damage to any target.\"";
    private const string ChillText = "+1: Surveil 1. If you put a noncreature, nonland card into your graveyard this way, put that card into your hand."
        + "\n−6: You get an emblem with \"Whenever you cast a spell, draw a card.\"";
    private const string Local = """
        {"card":"Visitor","note":"Test a new source.","loyalty":[
          {"cost":2,"line":"+2: Add {U}{U}{U}.","action":"addMana","color":"blue","count":3}
        ]}
        """;

    private const string Strategist = "Jace, Arcane Strategist";
    private const string StrategistText = "Whenever you draw your second card each turn, put a +1/+1 counter on target creature you control.\n+1: Draw a card.";
    private const string Theorist = "The Theorist, Jace Beleren";
    private const string TheoristText = "At the beginning of each opponent's draw step, you draw a card."
        + "\n+1: Create a 1/1 blue Illusion creature token."
        + "\n−6: Draw three cards. Then put X +1/+1 counters on each creature you control, where X is the number of cards in your hand.";
    private const string Conduit = "Ral, Storm Conduit";
    private const string ConduitText = "Whenever you cast or copy an instant or sorcery spell, Ral deals 1 damage to target opponent or planeswalker."
        + "\n+2: Scry 1.\n−2: When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.";

    internal static GoldfishCard ReadStrategist() => Read(Strategist, Walker, StrategistText);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_DrawForLoyalty_SecondDrawUsesLegalTargetOnce(bool stack)
    {
        Play(ReadStrategist(), stack, (player, source) =>
        {
            var seat = (TableGame.Seat)player.Driver;
            var hidden = AddCreature(seat, Creature("Hidden", 6) with { OracleText = "Shroud" });
            var target = AddCreature(seat, Creature("Target", 1));
            player.Draw(1);
            int before = player.Hand.Count;
            player.ActivateCardModels();
            player.ActivateCardModels();
            Assert.Equal(before + 1, player.Hand.Count);
            Assert.Equal(0, hidden.PowerCounters);
            Assert.Equal(1, target.PowerCounters);
            Assert.Equal(5, source.LoyaltyCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_FinisherOnlyWithCreature_CountsCardsAfterDrawing(bool stack)
    {
        var walker = Read(Theorist, Walker, TheoristText);
        Play(walker, stack, (player, source) =>
        {
            source.LoyaltyCounters = 6;
            player.ActivateCardModels();
            Assert.Equal(7, source.LoyaltyCounters);
            Assert.Single(player.Board, p => p.Card.CreatureSubtypes.Contains("Illusion"));
        });
        Play(walker, stack, (player, source) =>
        {
            var target = AddCreature((TableGame.Seat)player.Driver, Creature("Target", 1));
            source.LoyaltyCounters = 6;
            int hand = player.Hand.Count;
            player.ActivateCardModels();
            Assert.True(source.Removed);
            Assert.Equal(hand + 3, player.Hand.Count);
            Assert.Equal(player.Hand.Count, target.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayTurn_OpponentDrawStep_NotUpkeepOrAdditionalDraws(bool stack)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(Theorist, Walker, TheoristText), .. Enumerable.Repeat(Blank, 17)]);
        decks[1] = Deck([Blank], [.. Enumerable.Repeat(Blank, 18)]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        int before = 0;
        bool observed = false;
        game.Run(default, active =>
        {
            var owner = game.Seats[0].Player;
            if (game.Turn == 1)
            {
                Assert.True(owner.Cast(1, free: true));
                before = owner.Library.Length;
            }
            else if (game.Turn == 2)
            {
                Assert.Equal(before, owner.Library.Length);
                active.Player.PlayOwnTurn();
                Assert.Equal(before - 1, owner.Library.Length);
                active.Player.Draw(2);
                Assert.Equal(before - 1, owner.Library.Length);
                Assert.Null(pilot?.StopReason);
                observed = true;
            }
        });
        Assert.True(observed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayTurn_TheoristDrawIsSecondDrawOnOpponentsTurn_StrategistCountersOnce(bool stack)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [ReadStrategist(), Read(Theorist, Walker, TheoristText), .. Enumerable.Repeat(Blank, 16)]);
        decks[1] = Deck([Blank], [.. Enumerable.Repeat(Blank, 18)]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool observed = false;
        game.Run(default, active =>
        {
            var owner = game.Seats[0].Player;
            if (game.Turn == 1)
            {
                Assert.True(owner.Cast(1, free: true));
                Assert.True(owner.Cast(2, free: true));
                AddCreature(active, Creature("Recipient", 1));
            }
            else if (game.Turn == 2)
            {
                var target = Assert.Single(owner.Board, p => p.Creature);
                // Model the first draw on this opponent's turn before their draw step.
                owner.Draw(1);
                Assert.Equal(0, target.PowerCounters);
                int before = owner.Library.Length;
                active.Player.PlayOwnTurn();
                Assert.Equal(before - 1, owner.Library.Length);
                Assert.Equal(1, target.PowerCounters);
                Assert.Null(pilot?.StopReason);
                observed = true;
            }
        });
        Assert.True(observed);
    }

    [Fact]
    public void Cast_ConduitOpponentBecomesIllegalBeforeResolution_DamageDoesNotRetarget()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(Conduit, Walker, ConduitText), Instant, .. Enumerable.Repeat(Blank, 16)]);
        Action? respond = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, RecordTrace = true, BeforePriority = _ => respond?.Invoke() };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool observed = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Assert.True(active.Player.Cast(1, free: true));
            var chosen = game.OpponentWithHighestThreat(active, requireTargetable: true)!;
            double[] before = game.Seats.Select(seat => seat.Life).ToArray();
            respond = () =>
            {
                if (pilot.Depth != 2)
                {
                    return;
                }
                respond = null;
                Assert.True(game.CanShootPlayer(chosen));
                game.ProtectUntilUntap(chosen);
                Assert.False(game.CanShootPlayer(chosen));
                Assert.NotNull(game.OpponentWithHighestThreat(active, requireTargetable: true));
            };
            Assert.True(active.Player.Cast(2, free: true));
            Assert.Null(respond);
            Assert.Contains(pilot.Trace, entry => entry.EndsWith(" AllTargetsIllegal", StringComparison.Ordinal));
            Assert.Equal(before, game.Seats.Select(seat => seat.Life));
            Assert.Null(pilot.StopReason);
            observed = true;
        });
        Assert.True(observed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_CopyNextInstant_TriggersDamageForCastAndCopyOnlyOnce(bool stack)
    {
        Play(Read(Conduit, Walker, ConduitText), stack, (player, source) =>
        {
            var game = ((TableGame.Seat)player.Driver).Game;
            source.LoyaltyCounters = 3;
            double life = game.Seats.Sum(seat => seat.Life);
            int before = player.Library.Length;
            player.ActivateCardModels();
            Assert.Equal(1, source.LoyaltyCounters);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(before - 2, player.Library.Length);
            Assert.Equal(life - 2, game.Seats.Sum(seat => seat.Life));
            Assert.True(player.Cast(3, free: true));
            Assert.Equal(life - 3, game.Seats.Sum(seat => seat.Life));
        }, nextSpell: Instant with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_NoInstantOrSorceryInHand_ScriesSpareLandToBottom(bool stack)
    {
        Play(Read(Conduit, Walker, ConduitText), stack, (player, source) =>
        {
            int before = player.TopCard;
            Assert.True(player.Card(before).IsLand);
            int hand = player.Hand.Count;
            player.ActivateCardModels();
            Assert.Equal(6, source.LoyaltyCounters);
            Assert.NotEqual(before, player.TopCard);
            Assert.Equal(hand, player.Hand.Count);
        }, nextSpell: Land, filler: Land);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_ZeroRemainingLoyalty_CopySurvivesButPermanentDamageTriggerGone(bool stack)
    {
        Play(Read(Conduit, Walker, ConduitText), stack, (player, source) =>
        {
            var game = ((TableGame.Seat)player.Driver).Game;
            source.LoyaltyCounters = 2;
            double life = game.Seats.Sum(seat => seat.Life);
            int before = player.Library.Length;
            player.ActivateCardModels();
            Assert.True(source.Removed);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(before - 2, player.Library.Length);
            Assert.Equal(life, game.Seats.Sum(seat => seat.Life));
        }, nextSpell: Instant with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] });
    }

    [Theory]
    [InlineData("copyNextInstantOrSorcery", "-2: Copy an artifact.")]
    [InlineData("scry", "-2: Scry 1.")]
    public void Read_IncompleteOrWrongLoyaltyAction_RejectsDocument(string action, string line)
    {
        var json = $$"""
            {"card":"Scout","note":"Invalid mode.","loyalty":[
              {"line":"{{line}}","cost":-2,"action":"{{action}}"}
            ]}
            """;
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(json));
    }

    [Theory]
    [InlineData(Strategist, StrategistText)]
    [InlineData(Theorist, TheoristText)]
    [InlineData(Conduit, ConduitText)]
    public void Activate_DisabledWalker_NoNameBasedAbilities(string name, string text)
    {
        var disabled = GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Play(Read(name, Walker, text, disabled), false, (player, source) =>
        {
            int hand = player.Hand.Count;
            player.ActivateCardModels();
            Assert.Equal(4, source.LoyaltyCounters);
            Assert.Equal(hand, player.Hand.Count);
            Assert.Single(player.Board);
            Assert.Empty(source.Card.Rules);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activate_RenamedWalker_DifferentDrawAmountAndCost(bool stack)
    {
        const string document = """
            {"card":"Scholar","note":"Draw for loyalty.","loyalty":[
              {"line":"+2: Draw two cards.","cost":2,"action":"draw","count":2}
            ]}
            """;
        Play(Read("Scholar", Walker, "+2: Draw two cards.", GoldfishMerchantTests.LocalRules(document)), stack, (player, source) =>
        {
            int before = player.Hand.Count;
            player.ActivateCardModels();
            Assert.Equal(before + 2, player.Hand.Count);
            Assert.Equal(6, source.LoyaltyCounters);
        });
    }

    [Fact]
    public void Load_OverrideKeepsLoyaltyButDropsSecondDraw_RequiresEveryBundledLine()
    {
        var error = Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules("""
            {"card":"Jace, Arcane Strategist","note":"Omitted the second draw.","loyalty":[
              {"line":"+1: Draw a card.","cost":1,"action":"draw","count":1}
            ]}
            """));
        Assert.Contains("partial override removes", error.Message);
    }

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
    [InlineData(Ral, RalText + StormReminder)]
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
    public void Activate_PrintedStormReminder_DrawsThenGrantsStorm(bool stack)
    {
        var source = Card(Ral, "Legendary Planeswalker — Ral", RalText + StormReminder, "{2}{U}{R}", 4);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            GoldfishCardRules.Default);
        var walker = Assert.Single(cards);
        Assert.Contains(walker.LoyaltyModes, mode => mode.Cost == -10);
        Assert.Equal(GoldfishCardStatus.Full, walker.ReadingStatus);
        Play(walker, stack, (player, permanent) =>
        {
            permanent.LoyaltyCounters = 10;
            int before = player.Library.Length;
            player.ActivateCardModels();
            Assert.Equal(3, before - player.Library.Length);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(5, before - player.Library.Length);
        }, nextSpell: Instant with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] });
    }

    [Theory]
    [InlineData(" (Draw another card.)")]
    [InlineData(StormReminder + " Draw another card.")]
    public void Read_StormEmblemExtraRider_DoesNotBind(string suffix)
    {
        var walker = Read(Ral, Walker, RalText + suffix);
        Assert.DoesNotContain(walker.LoyaltyModes, mode => mode.Cost == -10);
        Assert.NotEqual(GoldfishCardStatus.Full, walker.ReadingStatus);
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

    [Fact]
    public void Cast_CopiedCounterKeepsStackTarget_OriginalHasNoTargetAndOnlyOneCardMoves()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1), new StackAnswer(0, 2, 2))
        {
            UseCardModels = true,
            RecordTrace = true,
        };
        var decks = Create();
        var counter = TableAnswerTestDecks.Interaction("Counter target spell.");
        var conduit = Read(Conduit, Walker, ConduitText);
        decks[0] = Deck([Blank], [Creature("Beast", 2), counter, conduit]);
        decks[1] = Deck([Blank], [counter]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var source = new GoldfishPlayer.Permanent(conduit, 3, 1, false, false, 0);
            active.Player.ResolveLoyalty(source, conduit.LoyaltyModes.Single(m => m.Cost == -2), null);
            active.Player.Mana.Float(new Mana(GoldfishCard.ManaColor.Blue, 1));
            game.Seats[1].Player.Mana.Float(new Mana(GoldfishCard.ManaColor.Blue, 1));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Equal(StackOutcome.Countered, pilot.Outcome(2));
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.Outcome(3));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(5));
            Assert.Equal(2, active.Player.SpellsCastThisTurn);
            Assert.Equal(2, Assert.Single(active.Player.Graveyard));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_CopiedExileUsesOriginalPermanent_OriginalLosesTarget(bool targeted)
    {
        var exile = TableAnswerTestDecks.Interaction("Exile target creature. Its controller gains life equal to its power.");
        Assert.NotNull(exile.TypedTarget);
        Play(Read(Conduit, Walker, ConduitText), true, (player, source) =>
        {
            var seat = (TableGame.Seat)player.Driver;
            var pilot = seat.Game.StackPilot!;
            var opponent = seat.Game.Seats[1];
            var victim = AddCreature(opponent, Creature("Bear", 2));
            source.LoyaltyCounters = 3;
            player.ActivateCardModels();
            bool resolved = targeted
                ? pilot.CastTargeted(seat, 2, new GoldfishStackPilot.Aim(opponent, victim))
                : player.Cast(2, free: true, target: new TableRemoval.Target(opponent, victim, exile.TableInteraction, seat));
            Assert.False(resolved);
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot.RootOutcome);
            Assert.True(victim.Removed);
            Assert.Equal(2, Assert.Single(player.Graveyard));
        }, nextSpell: exile);
    }

    [Fact]
    public void Cast_CopiedGenericRemoval_IllegalOriginalAlsoSkipsDraw()
    {
        var destroy = TableAnswerTestDecks.Interaction("Destroy target creature.\nDraw a card.");
        Assert.Equal(TableRemoval.Kind.Targeted, destroy.TableInteraction.Kind);
        Assert.Null(destroy.TableInteraction.TargetRule);
        Assert.Contains(destroy.Effects, effect => effect.Kind == EffectKind.Draw);
        Play(Read(Conduit, Walker, ConduitText), true, (player, source) =>
        {
            var seat = (TableGame.Seat)player.Driver;
            var opponent = seat.Game.Seats[1];
            var victim = AddCreature(opponent, Creature("Bear", 2));
            source.LoyaltyCounters = 3;
            player.ActivateCardModels();
            int before = player.Library.Length;
            Assert.False(player.Cast(2, free: true, target: new TableRemoval.Target(opponent, victim, destroy.TableInteraction, seat)));
            Assert.Equal(StackOutcome.AllTargetsIllegal, seat.Game.StackPilot!.RootOutcome);
            Assert.True(victim.Removed);
            Assert.Equal(before - 1, player.Library.Length);
            Assert.Equal(2, Assert.Single(player.Graveyard));
        }, nextSpell: destroy);
    }

    [Fact]
    public void Cast_OriginalCounteredBeforeCopyTrigger_StillCopiesAnnouncedTargets()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        var decks = Create();
        var conduit = Read(Conduit, Walker, ConduitText);
        var bounce = TableAnswerTestDecks.Interaction("Return target creature to its owner's hand.");
        decks[0] = Deck([Blank], [bounce, conduit]);
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell.")]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var source = new GoldfishPlayer.Permanent(conduit, 2, 1, false, false, 0);
            active.Player.ResolveLoyalty(source, conduit.LoyaltyModes.Single(m => m.Cost == -2), null);
            var opponent = game.Seats[1];
            var victim = AddCreature(opponent, Creature("Bear", 2));
            opponent.Player.Mana.Float(new Mana(GoldfishCard.ManaColor.Blue, 1));
            Assert.False(pilot.CastTargeted(active, 1, new GoldfishStackPilot.Aim(opponent, victim)));
            Assert.Equal(StackOutcome.Countered, pilot.RootOutcome);
            Assert.True(victim.Removed);
            Assert.Equal(1, Assert.Single(active.Player.Graveyard));
            Assert.Equal(1, active.Player.SpellsCastThisTurn);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_CopiedReanimation_OriginalCannotChooseAReplacement(bool stack)
    {
        var spell = GoldfishReanimationTests.Read(false);
        Play(Read(Conduit, Walker, ConduitText), stack, (player, source) =>
        {
            source.LoyaltyCounters = 3;
            player.ResolveLoyalty(source, source.Card.LoyaltyModes.Single(m => m.Cost == -2), null);
            player.DiscardCard(3);
            player.DiscardCard(4);
            Assert.False(player.Cast(2, free: true));
            Assert.Equal(3, Assert.Single(player.Board, p => p.Creature).Id);
            Assert.Equal(37, player.Driver.Life);
            Assert.Contains(4, player.Graveyard);
            Assert.Single(player.Graveyard, id => id == 2);
        }, nextSpell: spell, filler: TableTestDecks.Creature("Body", 2) with { ManaValue = 3 });
    }

    [Fact]
    public void Cast_CopiedProtection_GrantsHexproofWhileOriginalIsPending()
    {
        GoldfishStackPilot? pilot = null;
        bool protectedWithOriginalPending = false;
        var spell = TableAnswerTestDecks.Interaction("You gain hexproof until end of turn.");
        Play(Read(Conduit, Walker, ConduitText), true, (player, source) =>
        {
            source.LoyaltyCounters = 3;
            player.ActivateCardModels();
            pilot = ((TableGame.Seat)player.Driver).Game.StackPilot;
            Assert.True(player.Cast(2, free: true));
            Assert.True(protectedWithOriginalPending);
            Assert.Equal(2, Assert.Single(player.Graveyard));
        }, () =>
        {
            if (pilot?.Depth == 1 && pilot.HasPlayerHexproof(0))
            {
                protectedWithOriginalPending = true;
            }
        }, nextSpell: spell);
    }

    private static void Play(GoldfishCard card, bool stack, Action<GoldfishPlayer, GoldfishPlayer.Permanent> check, Action? priority = null,
        GoldfishCard? nextSpell = null, GoldfishCard? filler = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [card, nextSpell ?? Instant, .. Enumerable.Repeat(filler ?? Instant, 16)]);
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
