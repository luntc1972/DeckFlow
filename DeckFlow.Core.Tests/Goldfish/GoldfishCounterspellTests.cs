using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishCounterspellTests
{
    private const string Veto = "This spell can't be countered.\nCounter target noncreature spell.";
    private const string Bird = "Counter target enchantment, instant, or sorcery spell. Its controller creates a 2/2 blue Bird creature token with flying.";
    private const string Flare = "You may sacrifice a nontoken blue creature rather than pay this spell's mana cost.\nCounter target spell.";
    private const string All = "Choose one —\n• Counter all other spells.";
    private const string Reject = "Counter target spell. If that spell's mana value was 3 or less, proliferate.";
    private const string Return = "Return target spell to its owner's hand.";
    private const string Gift = "Gift a Treasure\n" + Return + " If the gift was promised, players can't cast spells this turn.";

    private const string GiftReminder = "(You may promise an opponent a gift as you cast this spell. If you do, they create a Treasure token before its other effects. It's an artifact with \"{T}, Sacrifice this token: Add one mana of any color.\")";

    private const string Shield = "Fierce Guardianship";
    private const string ShieldLine = "If you control a commander, you may cast this spell without paying its mana cost.\nCounter target noncreature spell.";
    private const string Offer = "An Offer You Can't Refuse";
    private const string OfferLine = "Counter target noncreature spell. Its controller creates two Treasure tokens.";
    private const string Reminder = " (They're artifacts with \"{T}, Sacrifice this token: Add one mana of any color.\")";

    [Theory]
    [InlineData(false, true, false, 0, true)]
    [InlineData(true, true, false, 0, true)]
    [InlineData(false, false, false, 3, true)]
    [InlineData(true, false, false, 3, true)]
    [InlineData(true, true, true, 2, false)]
    [InlineData(false, true, true, 2, false)]
    [InlineData(true, true, true, 3, true)]
    [InlineData(false, false, false, 2, false)]
    public void Cast_CommanderAlternative_ChecksLiveBoardAndPaysOnce(bool stack, bool deploy, bool remove, int mana, bool counters)
    {
        var answer = Read(Shield, ShieldLine, cost: "{2}{U}", value: 3);
        var pilot = stack ? Script() : null;
        pilot?.UseTablePolicy();
        Run(pilot, Threat(), answer, null, game =>
        {
            var responder = game.Seats[1];
            var player = responder.Player;
            if (deploy)
            {
                player.Resolve(0);
                if (remove)
                {
                    player.Remove(Assert.Single(player.Board));
                }
            }
            bool free = deploy && !remove;
            var taxed = player.CostToPay(1, out int tax, out _, additionalCost: new Cost { Generic = 1 });
            Assert.Equal(free ? 1 : 4, GoldfishPlayer.ManaNeeded(taxed, tax));
            player.Mana.Float(new Mana(ManaColor.Blue, mana));

            Assert.Equal(!counters, game.Seats[0].Player.Cast(1, free: true));
            Assert.Equal(counters ? 1 : 0, responder.CounterspellsUsed);
            Assert.Equal(counters ? 1 : 0, game.Seats[0].SpellsCountered);
            Assert.Equal(!counters, player.Hand.Contains(1));
            Assert.Equal(counters && !free ? mana - 3 : mana, player.Mana.Available);
        }, fundFirst: false, commander: Body("Captain", 1, 1));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_ControllerTreasures_CreatesOneBatchAfterPriority(bool stack, bool local)
    {
        var line = local ? OfferLine.Replace("two", "three") : OfferLine;
        var rules = local ? Rules("Bargain", new { action = "counter", target = "noncreature", line, controllerTreasures = 3 }) : null;
        var answer = Read(local ? "Bargain" : Offer, line + Reminder, rules);
        Assert.False(TableCounterspell.Matches(answer, Body("Creature", 2, 2)));
        Assert.Empty(answer.Effects);
        var observer = Blank with
        {
            Name = "Treasurer",
            IsPermanent = true,
            Types = CardType.Enchantment,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.TokenBatchEntered, 1)],
        };
        TableGame? current = null;
        bool responded = false;
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (current is not null && pilot!.Depth == 2 && !responded)
                {
                    responded = true;
                    Assert.Equal(0, current.Seats[0].Player.TokenCount(GoldfishTokenType.Treasure));
                    Assert.Equal(0, current.Seats[1].Player.Mana.Available);
                }
            },
        } : null;
        pilot?.UseTablePolicy();
        Run(pilot, Threat(), answer, null, game =>
        {
            current = game;
            var active = game.Seats[0];
            Assert.True(active.Player.Hand.Remove(2));
            active.Player.Resolve(2);
            double life = active.Life;
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(stack, responded);
            Assert.Equal(1, game.Seats[1].CounterspellsUsed);
            Assert.Equal(1, active.SpellsCountered);
            Assert.Equal(local ? 3 : 2, active.Player.TokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(life + 1, active.Life);
            Assert.Equal(0, game.Seats[1].Player.TokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(0, game.Seats[1].Player.Mana.Available);
        }, rules, defense: observer);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Cast_TargetGoneOrOfferCountered_NoTreasures(int target)
    {
        var pilot = Script(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, target));
        Run(pilot, Threat(), Read(Offer, OfferLine), Interaction("Counter target spell."), game =>
        {
            Assert.Equal(target == 2, game.Seats[0].Player.Cast(1, free: true));
            Assert.Equal(target == 1 ? StackOutcome.AllTargetsIllegal : StackOutcome.Countered, pilot.Outcome(2));
            Assert.Equal(1, game.Seats[1].CounterspellsUsed);
            Assert.All(game.Seats, seat => Assert.Equal(0, seat.Player.TokenCount(GoldfishTokenType.Treasure)));
            Assert.DoesNotContain(1, game.Seats[1].Player.Hand);
        });
    }

    [Fact]
    public void Cast_ProtectedLegalTarget_StillReceivesTreasures()
    {
        var pilot = Script(new StackAnswer(1, 1, 1));
        Run(pilot, TableCounterspell.WithCounterProtection(Threat()), Read(Offer, OfferLine), null, game =>
        {
            Assert.True(game.Seats[0].Player.Cast(1, free: true));
            Assert.Equal(2, game.Seats[0].Player.TokenCount(GoldfishTokenType.Treasure));
        });
    }

    [Fact]
    public void Profile_RenamedCommanderCounter_ValidatesCompleteInstructions()
    {
        var rules = Rules("Guard", new { line = ShieldLine, action = "counter", target = "noncreature", freeWithCommander = true });
        var answer = Read("Guard", ShieldLine, rules);
        Assert.True(answer.FreeWithCommander);
        Assert.NotNull(TableCounterspell.Response(answer));
        Assert.True(TableCounterspell.Matches(answer, Threat()));
        Assert.False(TableCounterspell.Matches(answer, Body("Creature", 2, 2)));
        Assert.Throws<InvalidDataException>(() => Read("Guard", ShieldLine + " Draw a card.", rules));
        Assert.Throws<InvalidDataException>(() => Rules("Guard",
            new { line = ShieldLine, action = "counter", target = "noncreature", freeWithCommander = false }));
        Assert.Throws<InvalidDataException>(() => Rules("Guard",
            new { line = ShieldLine, action = "counter", target = "noncreature", controllerTreasures = 2 }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(11)]
    public void Load_ControllerTreasureCount_RequiresMatchingPrintedAmount(int count) =>
        Assert.Throws<InvalidDataException>(() => Rules("Bargain",
            new { action = "counter", target = "noncreature", line = OfferLine, controllerTreasures = count }));

    [Theory]
    [InlineData(Shield, ShieldLine)]
    [InlineData(Offer, OfferLine)]
    [InlineData(Offer, OfferLine + Reminder)]
    [InlineData("Dovin's Veto", Veto)]
    [InlineData("Swan Song", Bird)]
    [InlineData("Flare of Denial", Flare)]
    [InlineData("Reverse the Polarity", All)]
    [InlineData("Reject Imperfection", Reject)]
    [InlineData("Bilbo's Gambit", Gift)]
    public void Profile_ExactInstantOnly_DisabledOrStaleNeverFallsBackToCounter(string name, string text)
    {
        var original = Read(name, text);
        Assert.True(TableCounterspell.Matches(original, Threat()));
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        foreach (var invalid in new[] { Read(name, text, disabled), Read(name, text + " Draw a card."), Read(name, text, type: "Sorcery") })
        {
            Assert.False(invalid.FreeWithCommander);
            Assert.False(TableCounterspell.IsSupported(invalid));
            Assert.False(TableCounterspell.IsCounter(invalid));
            Assert.False(TableCounterspell.CannotBeCountered(invalid));
            Assert.False(invalid.Answers.HasFlag(Answer.Counterspell));
        }
    }

    [Fact]
    public void Load_ChangedCounterOrTargetWithoutMatchingText_RejectsRule()
    {
        Assert.Throws<InvalidDataException>(() => Rules("Wrong target", new { line = Veto, action = "counter", target = "any", uncounterable = true }));
        Assert.Throws<InvalidDataException>(() => Rules("Wrong limit", new { line = Reject, action = "counter", target = "any", proliferateAtMost = 4 }));
        Assert.Throws<InvalidDataException>(() => Rules("Wrong mode", new { line = All, action = "counterOthers", target = "any" }));
    }

    [Fact]
    public void Profile_ModalCounterAndGift_DoNotClaimOtherModesOrGift()
    {
        var modal = Read("Reverse the Polarity", All + "\n• Switch each creature's power and toughness until end of turn.");
        Assert.True(TableCounterspell.IsSupported(modal));
        Assert.NotEqual(GoldfishCardStatus.Full, modal.ReadingStatus);
        Assert.NotEqual(GoldfishCardStatus.Full, Read("Bilbo's Gambit", Gift).ReadingStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_RenamedBirdCounter_RespectsTargetAndRewardsControllerOnce(bool stack)
    {
        const string name = "Blue Omen";
        var rules = Rules(name, new
        {
            line = Bird,
            action = "counter",
            target = "enchantmentInstantSorcery",
            controllerToken = new { power = 2, toughness = 2, color = "blue", subtypes = "Bird", flying = true },
        });
        var answer = Read(name, Bird, rules);
        Assert.False(TableCounterspell.Matches(answer, Body("Creature", 2, 2)));
        var pilot = stack ? Script(new StackAnswer(1, 1, 1)) : null;
        Run(pilot, Threat(), answer, null, game =>
        {
            var active = game.Seats[0];
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(1, active.SpellsCountered);
            var bird = Assert.Single(active.Player.Board, p => p.Card.CreatureSubtypes.Contains("Bird"));
            Assert.True(bird.Card.HasFlying);
            Assert.Equal(2, bird.Power);
        }, rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ControllerReceivesConfiguredToken_UsesPrintedNumbersColorAndSubtypes(bool stack)
    {
        const string name = "Wild Denial";
        const string line = "Counter target spell. Its controller creates a 4/3 green Frog Lizard creature token.";
        var rules = Rules(name, new
        {
            line,
            action = "counter",
            target = "any",
            controllerToken = new { power = 4, toughness = 3, color = "green", subtypes = "Frog Lizard", flying = false },
        });
        var pilot = stack ? Script(new StackAnswer(1, 1, 1)) : null;
        Run(pilot, Threat(), Read(name, line, rules), null, game =>
        {
            var active = game.Seats[0];
            Assert.False(active.Player.Cast(1, free: true));
            var token = Assert.Single(active.Player.Board, p => p.Card.CreatureSubtypes.Contains("Frog"));
            Assert.Contains("Lizard", token.Card.CreatureSubtypes);
            Assert.False(token.Card.HasFlying);
            Assert.Equal(4, token.Power);
            Assert.Equal(3, token.BaseToughness);
            Assert.Equal(ManaColor.Green, token.Card.CreatureColors);
        }, rules);
    }

    [Fact]
    public void Load_TokenWithMismatchedFlyingOrNumbers_RejectsCounter()
    {
        foreach (var token in new[]
        {
            new { power = 2, toughness = 2, color = "blue", subtypes = "Bird", flying = false },
            new { power = 3, toughness = 2, color = "blue", subtypes = "Bird", flying = true },
        })
        {
            Assert.Throws<InvalidDataException>(() => Rules("Wrong creature",
                new { line = Bird, action = "counter", target = "enchantmentInstantSorcery", controllerToken = token }));
        }
    }

    [Fact]
    public void Profile_GiftAllowsOnlyBundledTextAndDeclining_AlsoSupportsSimpleReturn()
    {
        const string name = "Simple return";
        var simple = Rules(name, new { line = Return, action = "returnToHand", target = "any" });
        Assert.True(TableCounterspell.IsSupported(Read(name, Return, simple)));
        Assert.Throws<InvalidDataException>(() => Read(name, Gift, simple));

        const string rider = "If the gift was promised, players can't cast spells this turn.";
        static GoldfishCardRules GiftRules(string choice, string reminder, string extra) => Rules(name, new
        {
            line = Return,
            action = "returnToHand",
            target = "any",
            gift = new { policy = choice, line = "Gift a Treasure", reminder, rider = extra },
        });
        var rules = GiftRules("decline", GiftReminder, rider);
        string full = Gift.Replace("Treasure", "Treasure " + GiftReminder);
        Assert.True(TableCounterspell.IsSupported(Read(name, full, rules)));
        Assert.Throws<InvalidDataException>(() => Read(name, Return, rules));
        Assert.True(TableCounterspell.IsSupported(Read("Bilbo's Gambit", full)));
        Assert.False(TableCounterspell.IsSupported(Read("Bilbo's Gambit", Gift.Replace("Treasure", "Treasure (Draw three cards.)"))));
        Assert.Throws<InvalidDataException>(() => GiftRules("promise", GiftReminder, rider));
        Assert.Throws<InvalidDataException>(() => GiftRules("decline", GiftReminder, "Draw a card."));
        Assert.Throws<InvalidDataException>(() => GiftRules("decline", "(Draw a card.)", rider));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ReturnAnUncounterableSpell_PutsItInHandWithoutCountering(bool stack)
    {
        var spell = TableCounterspell.WithCounterProtection(Threat());
        var pilot = stack ? Script(new StackAnswer(1, 1, 1)) : null;
        Run(pilot, spell, Read("Bilbo's Gambit", Gift), null, game =>
        {
            var active = game.Seats[0];
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Contains(1, active.Player.Hand);
            Assert.DoesNotContain(1, active.Player.Graveyard);
            Assert.Equal(0, active.SpellsCountered);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_ResponseCounteredAboveThreat_DoesNotResolveItsRider(bool cannotBeCountered)
    {
        var first = cannotBeCountered ? Read("Dovin's Veto", Veto) : Read("Swan Song", Bird);
        var pilot = Script(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, 2));
        Run(pilot, Threat(), first, Interaction("Counter target spell."), game =>
        {
            var active = game.Seats[0];
            Assert.Equal(!cannotBeCountered, active.Player.Cast(1, free: true));
            Assert.Equal(cannotBeCountered ? StackOutcome.Resolved : StackOutcome.Countered, pilot.Outcome(2));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(3));
            Assert.DoesNotContain(active.Player.Board, p => p.Card.CreatureSubtypes.Contains("Bird"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AutomaticDefense_UsesCounterAllOnlyWhenOwnSpellWillSurvive(bool protectedSpell)
    {
        var pilot = Script();
        pilot.UseTablePolicy();
        var threat = protectedSpell ? TableCounterspell.WithCounterProtection(Threat()) : Threat();
        var answer = protectedSpell ? Read("Bilbo's Gambit", Gift) : Interaction("Counter target spell.");
        Run(pilot, threat, answer, null, game =>
        {
            var active = game.Seats[0];
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.Equal(protectedSpell, active.Player.Cast(1, free: true));
            Assert.Equal(1, game.Seats[1].CounterspellsUsed);
            Assert.Equal(protectedSpell ? 1 : 0, active.CounterspellsUsed);
            Assert.Equal(!protectedSpell, active.Player.Hand.Contains(2));
            Assert.Equal(protectedSpell ? 0 : 1, active.Player.Mana.Available);
        }, defense: Read("Reverse the Polarity", All));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveComboPieces_ReturnedSpell_StopsComboWithoutCountingAsCountered(bool stack)
    {
        var pilot = stack ? Script(new StackAnswer(1, 1, 1)) : null;
        Run(pilot, Body("Combo creature", 2, 0), Read("Bilbo's Gambit", Gift), null, game =>
        {
            var active = game.Seats[0];
            Assert.False(active.Player.Driver.ResolveComboPieces([1], [], []));
            Assert.Contains(1, active.Player.Hand);
            Assert.Equal(0, active.SpellsCountered);
            Assert.Equal(1, active.CombosStopped);
        });
    }

    [Fact]
    public void Cast_AllOtherSpellsMode_RemovesBothTheCounterAndOriginalSpell()
    {
        var pilot = Script(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, 2));
        Run(pilot, Threat(), Read("Swan Song", Bird), Read("Reverse the Polarity", All), game =>
        {
            Assert.False(game.Seats[0].Player.Cast(1, free: true));
            Assert.Equal(StackOutcome.Countered, pilot.Outcome(1));
            Assert.Equal(StackOutcome.Countered, pilot.Outcome(2));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(3));
            Assert.DoesNotContain(game.Seats[0].Player.Board, p => p.Card.CreatureSubtypes.Contains("Bird"));
        });
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(4, 1)]
    public void Cast_LegalTargetThatCannotBeCountered_StillUsesProliferateThreshold(int manaValue, int expected)
    {
        var pilot = Script(new StackAnswer(1, 1, 1));
        var spell = TableCounterspell.WithCounterProtection(Threat() with { ManaValue = manaValue });
        Run(pilot, spell, Read("Reject Imperfection", Reject), null, game =>
        {
            var piece = new GoldfishPlayer.Permanent(Body("Test", 2, 2), -1, 0, false, false, 2) { PowerCounters = 1 };
            game.Seats[1].Player.Board.Add(piece);
            Assert.True(game.Seats[0].Player.Cast(1, free: true));
            Assert.Equal(expected, piece.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Cast_AlternateSacrificePaidBeforePriority_NeverConsumesAToken(bool token, bool paid)
    {
        var pilot = Script(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, 2));
        Run(pilot, Threat(), Read("Flare of Denial", Flare), Interaction("Counter target spell."), game =>
        {
            var player = game.Seats[1].Player;
            player.Hand.Remove(2);
            var blue = Body("Blue creature", 2, 2) with { CreatureColors = ManaColor.Blue };
            var creature = new GoldfishPlayer.Permanent(blue, token ? -1 : 2, 0, false, true, 2);
            player.Board.Add(creature);
            Assert.True(game.Seats[0].Player.Cast(1, free: true));
            Assert.Equal(!paid, player.Board.Contains(creature));
            Assert.Equal(!paid, player.Hand.Contains(1));
            if (paid)
            {
                Assert.Equal(StackOutcome.Countered, pilot.Outcome(2));
            }
        }, fundFirst: false);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Cast_RenamedAlternateCost_UsesConfiguredColorOnly(bool green, bool counters)
    {
        const string name = "Leaf Shield";
        string text = Flare.Replace("blue", "green");
        var rules = Rules(name, new { line = text, action = "counter", target = "any", sacrificeNontokenCreature = "green" });
        var pilot = Script(new StackAnswer(1, 1, 1));
        Run(pilot, Threat(), Read(name, text, rules), null, game =>
        {
            var player = game.Seats[1].Player;
            var card = Body("Candidate", 2, 2) with { CreatureColors = green ? ManaColor.Green : ManaColor.Blue };
            var creature = new GoldfishPlayer.Permanent(card, 2, 0, false, true, 2);
            player.Hand.Remove(2);
            player.Board.Add(creature);
            Assert.Equal(!counters, game.Seats[0].Player.Cast(1, free: true));
            Assert.Equal(!counters, player.Board.Contains(creature));
            Assert.Equal(!counters, player.Hand.Contains(1));
        }, rules, fundFirst: false);
    }

    private static GoldfishCard Threat() => Spell("Threat", 5) with { Types = CardType.Sorcery };

    private static GoldfishStackPilot Script(params StackAnswer[] answers) => new(answers) { UseCardModels = true };

    private static GoldfishCardRules Rules(string name, object counterspell) =>
        LocalRules(JsonSerializer.Serialize(new { card = name, note = "Counterspell test.", counterspell }));

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null, string type = "Instant",
        string cost = "{U}", int value = 1)
    {
        var source = Card(name, type, text, cost, value);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static void Run(GoldfishStackPilot? pilot, GoldfishCard threat, GoldfishCard answer, GoldfishCard? second,
        Action<TableGame> act, GoldfishCardRules? rules = null, bool fundFirst = true, GoldfishCard? defense = null,
        GoldfishCard? commander = null)
    {
        var defender = Deck([commander ?? Blank], [answer, Blank]) with { CardRules = rules ?? GoldfishCardRules.Default };
        var game = new TableGame([Deck([Blank], [threat, defense ?? Blank]), defender, Deck([Blank], [second ?? Blank]), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool played = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            played = true;
            active.Player.Board.Add(new GoldfishPlayer.Permanent(Body("Established threat", 7, 7), -1, 0, false, false, 7));
            if (fundFirst)
            {
                game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            }
            game.Seats[2].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            act(game);
        });
        Assert.True(played);
    }
}
