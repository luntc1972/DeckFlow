using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishPhaseTests
{
    private const string Ward = "Teferi's Protection";
    private const string WardText = "Until your next turn, your life total can't change and you gain protection from everything. All permanents you control phase out.\nExile Teferi's Protection.";
    private const string Sweep = "Return all attacking creatures to their owners' hands.";
    private const string SnapshotSweep = "Return all attacking creatures to their owner's hand.";
    private const string Slip = "Put a +1/+1 counter on target creature. It phases out.";
    private const string SlipReminder = " (Treat it and anything attached to it as though they don't exist until its controller's next turn.)";
    private const string Mirror = "U.S.S. Defiant, Mirror Migrant";
    private const string Line = "When U.S.S. Defiant enters, it and up to one target creature you control phase out.";
    private const string MirrorText = "Flash\n" + Line + " (Treat them and anything attached to them as though they don’t exist until your next turn.)\nStation\n8+ | Flying";
    private const string Other = """
        {"card":"Rescue Ship","note":"Phase out with another creature.","abilities":[{
          "line":"When Rescue Ship enters, it and up to one target creature you control phase out.",
          "requires":"spacecraft","when":"selfEnters","kind":"phaseOut","target":"yourCreature",
          "upTo":1,"includeSource":true,"policy":"firstEligible"}]}
        """;

    [Theory]
    [InlineData("Slip Out the Back")]
    [InlineData("Hideaway")]
    public void PhaseOut_CreatureSpell_HonorsExactTextAndKeepsSameObject(string name)
    {
        var card = Read(name, Slip);
        Run(card, false, (seat, _) =>
        {
            var target = TableTestDecks.AddCreature(seat, TableTestDecks.Creature("Scout", 1));
            var spell = new TableRemoval.Target(seat, target, card.TableInteraction, seat.Game.Seats[1]);
            spell.Resolve();
            Assert.Empty(seat.Player.Board);
            Assert.False(target.Removed);
            Assert.Equal(1, target.PowerCounters);
            spell.Resolve();
            Assert.Equal(1, target.PowerCounters);
            TableGame.ReturnPhasedCreatures(seat.Game.Seats[1]);
            Assert.Empty(seat.Player.Board);
            TableGame.ReturnPhasedCreatures(seat);
            Assert.Same(target, Assert.Single(seat.Player.Board));
        });
    }

    [Theory]
    [InlineData(false, "Slip Out the Back", Slip + SlipReminder)]
    [InlineData(true, "Slip Out the Back", Slip + SlipReminder)]
    [InlineData(false, "Hideaway", Slip)]
    [InlineData(true, "Hideaway", Slip)]
    public void Cast_PhaseOutWithCounter_MatchesPrintedTextAndAppliesOnce(bool stack, string name, string text)
    {
        var card = Read(name, text);
        Assert.NotNull(card.TypedTarget);
        Assert.True(card.TableInteraction.IsSupported);
        Run(card, stack, (seat, _) =>
        {
            var owner = seat.Game.Seats[1];
            var target = TableTestDecks.AddCreature(owner, TableTestDecks.Creature("Scout", 1));
            var aim = new TableRemoval.Target(owner, target, card.TableInteraction, seat);
            Assert.True(seat.Player.Cast(1, free: true, target: aim));
            Assert.Equal(1, target.PowerCounters);
            Assert.DoesNotContain(target, owner.Player.Board);
            TableGame.ReturnPhasedCreatures(seat);
            Assert.DoesNotContain(target, owner.Player.Board);
            TableGame.ReturnPhasedCreatures(owner);
            Assert.Same(target, Assert.Single(owner.Player.Board));
        });
        Assert.True(card.IsModelled);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
    }

    [Fact]
    public void PhaseOut_StaleOrDisabled_DoesNotUseCardName()
    {
        var off = LocalRules("""{"card":"Slip Out the Back","enabled":false}""");
        Assert.NotEqual(GoldfishCardStatus.Full, Read("Slip Out the Back", Slip + SlipReminder, off).ReadingStatus);
        Assert.NotEqual(GoldfishCardStatus.Full, Read("Slip Out the Back", Slip + SlipReminder + " Draw a card.").ReadingStatus);
        Assert.False(Read("Slip Out the Back", Slip, off).TableInteraction.IsSupported);
        Assert.False(Read("Slip Out the Back", Slip + " Draw a card.").TableInteraction.IsSupported);
        Assert.Null(Read("Slip Out the Back", Slip, off).TypedTarget);
        Assert.Null(Read("Hideaway", Slip + " Draw a card.").TypedTarget);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhaseOut_MirrorEntry_PhasesBeforeUntapWithoutReentering(bool stack)
    {
        var card = Read(Mirror, MirrorText, ship: true);
        GoldfishPlayer.Permanent? before = null;
        Run(card, stack, (seat, _) =>
        {
            var p = seat.Player;
            Assert.True(p.Hand.Remove(1));
            p.Resolve(1, entersTapped: true, charge: 8);
            if (stack)
            {
                before = Assert.Single(p.Board);
                seat.Game.StackPilot!.FinishModelAction();
            }
            Assert.Empty(p.Board);
            Assert.Empty(p.Graveyard);
            p.EndTurnState();
            p.StartOwnTurn();
            var source = Assert.Single(p.Board);
            if (stack)
            {
                Assert.Same(before, source);
            }
            Assert.Equal(8, source.Charge);
            Assert.False(source.Tapped);
            Assert.False(source.Removed);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhaseOut_DisabledMirror_RemainsOnBoard(bool stack)
    {
        var rules = LocalRules("""{"card":"U.S.S. Defiant, Mirror Migrant","enabled":false}""");
        var card = Read(Mirror, MirrorText, rules, ship: true);
        Run(card, stack, (seat, _) =>
        {
            Assert.True(seat.Player.Hand.Remove(1));
            seat.Player.Resolve(1);
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Single(seat.Player.Board);
        }, rules);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PhaseOut_OptionalAlly_BindsBeforeResponsesAndRechecksTarget(bool stack, bool remove)
    {
        var rules = LocalRules(Other);
        var card = Read("Rescue Ship", MirrorText.Replace("U.S.S. Defiant", "Rescue Ship"), rules, ship: true);
        GoldfishPlayer.Permanent? ally = null;
        bool removed = false;
        Run(card, stack, (seat, _) =>
        {
            var p = seat.Player;
            ally = TableTestDecks.AddCreature(seat, TableTestDecks.Creature("Scout", 1));
            Assert.True(p.Hand.Remove(1));
            p.Resolve(1);
            seat.Game.StackPilot?.FinishModelAction();
            if (remove)
            {
                Assert.True(removed);
                Assert.Equal("Rescue Ship", Assert.Single(p.Board).Card.Name);
            }
            else
            {
                Assert.Empty(p.Board);
                TableGame.ReturnPhasedCreatures(seat);
                Assert.Equal(2, p.Board.Count);
                Assert.Contains(ally, p.Board);
            }
        }, rules, p =>
        {
            if (remove && !removed && ally is not null && p.Board.Count == 2)
            {
                removed = true;
                p.Remove(ally);
            }
        });
    }

    [Fact]
    public void PhaseOut_IncompatibleTarget_RejectsRule() =>
        Assert.Throws<InvalidDataException>(() => LocalRules(Other.Replace("yourCreature", "anyCreature")));

    [Theory]
    [InlineData(false, Sweep)]
    [InlineData(true, Sweep)]
    [InlineData(false, SnapshotSweep)]
    [InlineData(true, SnapshotSweep)]
    [InlineData(false, WardText)]
    [InlineData(true, WardText)]
    public void PhaseResponse_ChargedBeforePriority_ProtectsOrReturnsAllLiveAttackers(bool stack, string text)
    {
        bool protect = text == WardText;
        var card = protect ? Read(Ward, text, cost: "{2}{W}") : Read("Aetherize", text, cost: "{3}{U}");
        var other = GoldfishCardProfilerTests.Profile(Card("Zuran Orb", "Artifact", "Sacrifice a land: You gain 2 life.", "{0}", 0))
            .Library.First(c => c.Name == "Zuran Orb");
        var creature = TableTestDecks.Creature("Bear", 2);
        var gameDecks = TableTestDecks.Create();
        gameDecks[0] = Deck([Blank], [creature, creature]);
        gameDecks[1] = Deck([Blank], [card, other, Blank, Blank, Blank, Blank, Blank]);
        TableGame.Seat? defending = null;
        bool seen = false, ran = false;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (defending is null || defending.Player.Hand.Contains(1) || seen)
                {
                    return;
                }
                seen = true;
                Assert.Equal(0, defending.Player.Mana.Available);
                Assert.Single(defending.Player.Board);
                Assert.Equal(2, defending.Game.Seats[0].Player.Board.Count);
            },
        } : null;
        pilot?.UseTablePolicy();
        var game = new TableGame(gameDecks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            defending = game.Seats[1];
            var p = defending.Player;
            Assert.True(p.Hand.Remove(2));
            p.Resolve(2);
            var original = Assert.Single(p.Board);
            p.Mana.Float(new GoldfishCard.Mana(protect ? GoldfishCard.ManaColor.White : GoldfishCard.ManaColor.Blue, protect ? 3 : 4));
            for (int id = 1; id <= 2; id++)
            {
                Assert.True(attacker.Player.Hand.Remove(id));
                attacker.Player.Resolve(id);
            }
            var attackers = attacker.Player.Board.ToHashSet();
            TableGame.AnswerAttackingCreatures(defending, attacker, attackers);
            Assert.DoesNotContain(1, p.Hand);
            Assert.Equal(0, p.Mana.Available);
            Assert.Equal(stack, seen);
            if (protect)
            {
                Assert.True(defending.ProtectedUntilUntap);
                Assert.Empty(p.Board);
                Assert.Equal(2, attacker.Player.Board.Count);
                Assert.False(p.Mana.Pay(new GoldfishCard.Cost { Life = 1 }));
                p.Driver.DamageSelf(4);
                p.Driver.ChangeLife(5, checkForLoss: true);
                Assert.Equal(40, defending.Life);
                Assert.DoesNotContain(1, p.Graveyard);
                TableGame.ReturnPhasedCreatures(defending);
                Assert.Same(original, Assert.Single(p.Board));
                p.Driver.DamageSelf(4);
                Assert.Equal(36, defending.Life);
            }
            else
            {
                Assert.Empty(attacker.Player.Board);
                Assert.Contains(1, attacker.Player.Hand);
                Assert.Contains(2, attacker.Player.Hand);
                Assert.Same(original, Assert.Single(p.Board));
                Assert.Contains(1, p.Graveyard);
            }
            defending = null;
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Attack_CombatantPhasesOut_NeitherDealsNorReceivesDamage(bool stack, bool block)
    {
        var decks = TableTestDecks.Create();
        decks[1] = Deck([Blank], [Read("Slip Out the Back", Slip), Blank, Blank, Blank, Blank, Blank, Blank]);
        TableGame game = null!;
        GoldfishStackPilot? pilot = null;
        bool phased = false;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (seat == 0 && !phased && pilot!.CurrentStep == GoldfishStackPilot.TurnStep.DeclareBlockers)
                {
                    var owner = game.Seats[block ? 1 : 0];
                    owner.Player.PhaseOut(Assert.Single(owner.Player.Board));
                    phased = true;
                }
            },
        } : null;
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var defender = game.Seats[1];
            defender.Life = 2;
            defender.Player.Mana.Float(new GoldfishCard.Mana(GoldfishCard.ManaColor.Blue, 1));
            var bear = TableTestDecks.AddCreature(attacker, TableTestDecks.Creature("Bear", 2));
            if (block)
            {
                TableTestDecks.AddCreature(defender, TableTestDecks.Creature("Guard", 1,
                    new GoldfishCard.Effect(GoldfishCard.EffectKind.Lifelink, GoldfishCard.Trigger.Continuous, 1)));
            }
            TableCombat.Attack(game, attacker, [bear]);
            Assert.Equal(stack, phased);
            Assert.Empty(game.Seats[block ? 1 : 0].Player.Board);
            Assert.Equal(2, defender.Life);
            Assert.Null(defender.Loss);
        });
        Assert.True(ran);
    }

    [Fact]
    public void Attack_BlockerPhasesOut_BounceForecastIncludesBothTrampleHits()
    {
        var decks = TableTestDecks.Create();
        var bounce = TableAnswerTestDecks.Interaction("Return target creature to its owner's hand.");
        decks[1] = Deck([Blank], [bounce, bounce, TableAnswerTestDecks.Island, TableAnswerTestDecks.Island, Blank, Blank, Blank]);
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool phased = false;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (seat == 0 && !phased && pilot.CurrentStep == GoldfishStackPilot.TurnStep.DeclareBlockers)
                {
                    var player = game.Seats[1].Player;
                    player.PhaseOut(Assert.Single(player.Board, p => p.Creature));
                    player.Driver.ChangeLife(1, checkForLoss: true);
                    var attacker = game.Seats[0].Player.Board.First(p => !p.Card.HasFlying);
                    attacker.TemporaryTrample = true;
                    attacker.TemporaryDoubleStrike = true;
                    phased = true;
                }
            },
        };
        pilot.UseTablePolicy();
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var defender = game.Seats[1];
            defender.Life = 8;
            for (int id = 3; id <= 4; id++)
            {
                Assert.True(defender.Player.Hand.Remove(id));
                defender.Player.EnterLand(id, forceTapped: false);
            }
            Assert.Equal(2, pilot.CombatBounces(defender, 2).Count);
            TableTestDecks.AddCreature(defender, TableTestDecks.Creature("Guard", 2));
            var flyer = TableTestDecks.Creature("Bird", 4) with { HasFlying = true };
            TableCombat.Attack(game, attacker,
            [
                TableTestDecks.AddCreature(attacker, TableTestDecks.Creature("Giant", 4)),
                TableTestDecks.AddCreature(attacker, flyer),
                TableTestDecks.AddCreature(attacker, flyer),
            ]);
            Assert.Single(attacker.Player.Board);
            Assert.Equal(1, defender.Life);
        });
        Assert.True(phased);
    }

    private const string ShipName = "U.S.S. Stargazer, Here and There";
    private const string ShipText = "Station\n6+ | Flying\nPicard Maneuver — Whenever U.S.S. Stargazer attacks, "
        + "create a tapped and attacking 4/3 colorless Spacecraft Illusion artifact creature token with flying. "
        + "Exile that token at end of combat.";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Attack_StargazerAndWinota_ResolveBeforeOneDefenseWindow(bool protect, bool disabled)
    {
        var rules = disabled ? LocalRules("""{"card":"U.S.S. Stargazer, Here and There","enabled":false}""") : GoldfishCardRules.Default;
        var ship = Read(ShipName, ShipText, rules, ship: true);
        var source = Card("Winota, Joiner of Forces", "Legendary Creature — Human Warrior",
            "Whenever a non-Human creature you control attacks, look at the top six cards of your library. "
            + "You may put a Human creature card from among them onto the battlefield tapped and attacking. "
            + "It gains indestructible until end of turn. Put the rest of the cards on the bottom of your library in a random order.");
        var (_, profiled) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        var human = TableTestDecks.Creature("Volunteer", 2) with { CreatureSubtypes = ["Human"] };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Assert.Single(profiled)], [ship, .. Enumerable.Repeat(Blank, 6), human]) with { CardRules = rules };
        decks[1] = Deck([Blank], [protect ? Read(Ward, WardText, cost: "{2}{W}") : Read("Aetherize", Sweep, cost: "{3}{U}")]);
        int offers = 0;
        int maxDepth = 0;
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (seat != 0 || pilot.CurrentStep != GoldfishStackPilot.TurnStep.DeclareAttackers
                    || !game.Seats[1].Player.Hand.Contains(1))
                {
                    return;
                }
                maxDepth = Math.Max(maxDepth, pilot.Depth);
                if (pilot.Depth == 0)
                {
                    offers++;
                    var board = game.Seats[0].Player.Board;
                    Assert.Contains(board, p => p.Card.Name == human.Name && p.Tapped);
                    Assert.Equal(disabled ? 0 : 1, board.Count(p => p.Id < 0 && p.Tapped && p.Card.HasFlying
                        && p.Card.Power == 4 && p.Card.Toughness == 3 && p.Card.HasCreatureSubtype("Illusion")));
                }
            },
        };
        pilot.UseTablePolicy();
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var defender = game.Seats[1];
            defender.Life = 1;
            defender.Player.Mana.Float(new GoldfishCard.Mana(protect ? GoldfishCard.ManaColor.White : GoldfishCard.ManaColor.Blue,
                protect ? 3 : 4));
            var player = attacker.Player;
            player.Resolve(0, entersTapped: true);
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            var declared = Assert.Single(player.Board, p => p.Id == 1);
            declared.Charge = 6;
            TableCombat.Attack(game, attacker, [declared]);
            Assert.True(pilot.PassPriority(GoldfishStackPilot.TurnStep.EndOfCombat));
            Assert.DoesNotContain(player.Board, p => p.Id == -1);
            Assert.Equal(!protect, player.Hand.Contains(1));
            Assert.Equal(!protect, player.Hand.Contains(8));
            Assert.DoesNotContain(1, defender.Player.Hand);
            Assert.Equal(1, defender.Life);
        });
        Assert.Equal(disabled ? 1 : 2, maxDepth);
        Assert.Equal(1, offers);
    }

    [Fact]
    public void Attack_StargazerDefenderDiesBeforeTokenEnters_ExilesTokenInSoloCombat()
    {
        var ship = Read(ShipName, ShipText, ship: true);
        var deck = Deck([ship], [.. Enumerable.Repeat(Blank, 7)]);
        var game = new GoldfishGame(deck, PodProfile.ForBracket(3), 1, 0, new GoldfishStatistics(), new GoldfishScript
        {
            KeepOpeningHand = true,
            CombatRoll = () => 1,
        });
        var player = game.Player!;
        player.Open();
        var drain = TableTestDecks.Creature("Raider", 1,
            new GoldfishCard.Effect(GoldfishCard.EffectKind.OpponentLifeLoss, GoldfishCard.Trigger.SelfAttack, 1));
        player.Board.Add(new GoldfishPlayer.Permanent(ship, 0, -1, false, false, 5, ownerTurns: -1) { Charge = 6 });
        player.Board.Add(new GoldfishPlayer.Permanent(drain, -10, -1, false, false, 1, ownerTurns: -1));
        game.Rivals[0].Life = 1;
        game.Rivals[1].Life = 20;
        game.Rivals[2].Life = 30;

        GoldfishCombat.Attack(player);

        Assert.False(game.Rivals[0].Alive);
        Assert.Equal(18, game.Rivals[1].Life);
        Assert.DoesNotContain(player.Board, permanent => permanent.LeavesAfterCombat);
    }

    [Fact]
    public void Attack_Stargazer_RequiresMatchingPrintedInstructionAndToken()
    {
        Assert.Empty(Read(ShipName, ShipText.Replace("4/3", "3/3"), ship: true).Rules);
        const string name = "Beacon Vessel";
        string text = ShipText.Replace("U.S.S. Stargazer", name).Replace("4/3", "2/3");
        string line = text.Split('\n')[^1];
        string json = $$"""
            {"card":"Beacon Vessel","note":"Attacking token.","rules":[{"line":"{{line}}","when":"selfAttacks",
            "do":[{"action":"createToken","power":2,"toughness":3,"artifactSubtype":"Spacecraft",
            "subtype":"Illusion","color":"colorless","keyword":"flying","to":"tappedAndAttacking","exile":"endOfCombat"}]}]}
            """;
        var rules = LocalRules(json);
        Assert.Single(Read(name, text, rules, ship: true).Rules);
        Assert.Throws<InvalidDataException>(() => LocalRules(json.Replace("2/3", "4/3")));
        Assert.Throws<InvalidDataException>(() => Read(name, text.Replace("2/3", "4/3"), rules, ship: true));
    }

    [Fact]
    public void Attack_AvailableDefense_OffersOneDeclareAttackersWindowAfterAttackTriggers()
    {
        var defenderCard = Read("Aetherize", Sweep, cost: "{3}{U}");
        var decks = TableTestDecks.Create();
        var creature = TableTestDecks.Creature("Bear", 2,
            new GoldfishCard.Effect(GoldfishCard.EffectKind.LifeGain, GoldfishCard.Trigger.TeamAttack, 1));
        decks[0] = Deck([Blank], [creature]);
        decks[1] = Deck([Blank], [defenderCard]);
        int offers = 0;
        bool resolved = false;
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (seat == 0 && pilot.CurrentStep == GoldfishStackPilot.TurnStep.DeclareAttackers
                    && pilot.Depth == 0 && game.Seats[1].Player.Hand.Contains(1))
                {
                    offers++;
                    resolved = game.Seats[0].Life == 41;
                }
            },
        };
        pilot.UseTablePolicy();
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var defender = game.Seats[1];
            defender.Life = 1;
            defender.Player.Mana.Float(new GoldfishCard.Mana(GoldfishCard.ManaColor.Blue, 4));
            Assert.True(attacker.Player.Hand.Remove(1));
            attacker.Player.Resolve(1);
            TableCombat.Attack(game, attacker, [Assert.Single(attacker.Player.Board)]);
            Assert.Contains(1, attacker.Player.Hand);
            Assert.Equal(1, defender.Life);
        });
        Assert.True(resolved);
        Assert.Equal(1, offers);
    }

    [Theory]
    [InlineData(Ward, WardText, false)]
    [InlineData(Ward, WardText, true)]
    [InlineData("Aetherize", Sweep, false)]
    [InlineData("Aetherize", Sweep, true)]
    public void PhaseResponse_Disabled_NoPaymentOrProtection(string name, string text, bool stack)
    {
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Run(Read(name, text, disabled), stack, (defender, pilot) =>
        {
            pilot?.UseTablePolicy();
            var attacker = defender.Game.Seats[1];
            var creature = TableTestDecks.AddCreature(attacker, TableTestDecks.Creature("Attacker", 2));
            defender.Player.Board.Add(new GoldfishPlayer.Permanent(TableAnswerTestDecks.Island, 2, 0, true, false, 0));
            TableGame.AnswerAttackingCreatures(defender, attacker, [creature]);
            Assert.False(defender.ProtectedUntilUntap);
            Assert.Contains(1, defender.Player.Hand);
            Assert.Equal(1, defender.Player.Mana.Available);
            Assert.Contains(creature, attacker.Player.Board);
        }, disabled);
    }

    [Fact]
    public void Cast_CounteredProtection_NoPhaseOutOrLifeLockAndSpellGoesToGraveyard()
    {
        var deck = Deck([Blank], [Read(Ward, WardText)]);
        var other = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell.")]);
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        var game = new TableGame([deck, other, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, owner =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var creature = TableTestDecks.AddCreature(owner, TableTestDecks.Creature("Test", 2));
            game.Seats[1].Player.Mana.Float(new GoldfishCard.Mana(GoldfishCard.ManaColor.Blue, 1));
            Assert.False(owner.Player.Cast(1, free: true));
            Assert.Equal(StackOutcome.Countered, pilot.RootOutcome);
            Assert.False(owner.ProtectedUntilUntap);
            Assert.Contains(1, owner.Player.Graveyard);
            Assert.Contains(creature, owner.Player.Board);
            owner.Player.Driver.DamageSelf(1);
            Assert.Equal(39, owner.Life);
            ran = true;
        });
        Assert.True(ran);
    }

    [Fact]
    public void PhaseResponse_AlternateWordingAndNoExile_UsesDefinitionAndChecksLiveText()
    {
        var other = LocalRules("""
            {"card":"Sanctuary","note":"Phase out and lock life.","abilities":[
              {"line":"All permanents you control phase out. Until your next turn, you gain protection from everything and your life total can't change.",
              "requires":"instant","when":"resolve","kind":"phaseOut","objects":"yourPermanents","policy":"whenAttacked",
              "protection":"everything","lockLife":true,"until":"yourNextTurn","exileSelf":false}]}
            """);
        const string Printed = "All permanents you control phase out. Until your next turn, you gain protection from everything and your life total can't change.";
        var card = Read("Sanctuary", Printed, other);
        Assert.True(card.CombatResponse);
        Assert.False(card.ExileOnResolution);
        Assert.Throws<InvalidDataException>(() => Read("Sanctuary", Printed + "\nExile Sanctuary.", other));
    }

    [Theory]
    [InlineData(Sweep)]
    [InlineData(SnapshotSweep)]
    public void PhaseResponse_OwnerWording_OneReadLineAndOneEffect(string text)
    {
        var card = Read("Aetherize", text);
        Assert.True(card.IsModelled);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.True(card.CombatResponse);
        Assert.Equal(GoldfishCard.EffectKind.ReturnAttackers, Assert.Single(card.Effects).Kind);
        var line = Assert.Single(card.Lines);
        Assert.Equal(text, line.Text);
        Assert.Equal(GoldfishLineStatus.Read, line.Status);
        var off = LocalRules("""{"card":"Aetherize","enabled":false}""");
        Assert.False(Read("Aetherize", text, off).CombatResponse);
    }

    [Theory]
    [InlineData("Return all blocking creatures to their owner's hand.")]
    [InlineData("Return target attacking creature to its owner's hand.")]
    [InlineData(SnapshotSweep + " Draw a card.")]
    [InlineData(Sweep + "\n" + SnapshotSweep)]
    public void PhaseResponse_DifferentOrDuplicateInstructions_DoNotBind(string text)
    {
        var card = Read("Aetherize", text);
        Assert.False(card.CombatResponse);
        Assert.DoesNotContain(card.Effects, effect => effect.Kind == GoldfishCard.EffectKind.ReturnAttackers);
    }

    [Fact]
    public void PhaseResponse_ExplicitAlternateLine_OnlyChangesOwnerNumber()
    {
        const string Rule = """
            {"card":"Storm Warning","note":"Bounce attackers.","abilities":[
              {"line":"Return all attacking creatures to their owners' hands.","requires":"instant",
              "alternateLine":"Return all attacking creatures to their owner's hand.",
              "when":"resolve","kind":"returnToHand","objects":"attackingCreatures","policy":"whenAttacked"}]}
            """;
        var rules = LocalRules(Rule);
        Assert.True(Read("Storm Warning", SnapshotSweep, rules).CombatResponse);
        Assert.True(Read("Storm Warning", Sweep, rules).CombatResponse);
        Assert.Throws<InvalidDataException>(() => LocalRules(Rule.Replace(SnapshotSweep, SnapshotSweep.Replace("attacking", "blocking"))));
        Assert.Throws<InvalidDataException>(() => LocalRules(Rule.Replace(SnapshotSweep, Sweep)));
        Assert.Throws<InvalidDataException>(() => LocalRules(Rule.Replace(Sweep, "Draw a card.")));
    }

    [Fact]
    public void PhaseResponse_StaleOrDisabled_RequiresBothMatchingAbilities()
    {
        var off = LocalRules("""{"card":"Teferi's Protection","enabled":false}""");
        Assert.False(Read(Ward, WardText, off).CombatResponse);
        Assert.False(Read(Ward, WardText.Split('\n')[0]).CombatResponse);
        Assert.False(Read("Aetherize", Sweep + " Draw a card.").CombatResponse);
        var other = LocalRules("""
            {"card":"Storm Warning","note":"Bounce attackers.","abilities":[
              {"line":"Return all attacking creatures to their owners' hands.","requires":"instant",
              "when":"resolve","kind":"returnToHand","objects":"attackingCreatures","policy":"whenAttacked"}]}
            """);
        Assert.True(Read("Storm Warning", Sweep, other).CombatResponse);
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null, bool ship = false, string cost = "{U}")
    {
        var source = Card(name, ship ? "Legendary Artifact — Spacecraft" : "Instant", text, ship ? "{2}" : cost, ship ? 2 : 1);
        if (ship)
        {
            source = source with { Power = "5", Toughness = "5" };
        }
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard source, bool stack, Action<TableGame.Seat, GoldfishStackPilot?> test,
        GoldfishCardRules? rules = null, Action<GoldfishPlayer>? priority = null)
    {
        var deck = Deck([Blank], [source, Blank, Blank, Blank, Blank, Blank, Blank]) with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        GoldfishPlayer? current = null;
        bool ran = false;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (current is not null)
                {
                    priority?.Invoke(current);
                }
            },
        } : null;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                current = seat.Player;
                test(seat, pilot);
                current = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
