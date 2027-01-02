using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies the table's removal and counterspell opportunities before a commander attacks.</summary>
public sealed class TablePrecombatAnswerTests
{
    /// <summary>Checks that reserved removal can resolve before the threatening attack ability triggers.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Attack_UsesOneReservedInstantBeforeTheCommanderCanTrigger(bool stack)
    {
        GoldfishCard commander = Body("Recurring commander", 3, 2) with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.EntersOrAttacks, 1)],
        };
        GoldfishCard removal = Interaction("Destroy target creature.");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander], []);
        decks[0] = Deck([Blank], [removal, Island]);
        decks[3] = Deck([Blank], [removal, Island]);
        TableGame game = AttackGame(decks, stack);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            attacker.Player.Hand.Clear();
            Permanent commanderInPlay = Place(attacker, 0);
            TableGame.Seat first = game.Seats[0];
            TableGame.Seat next = game.Seats[3];
            Permanent firstMana = Prepare(first, hand: 1, land: 2);
            Permanent nextMana = Prepare(next, hand: 1, land: 2);
            first.OwnTurns = 4;
            next.OwnTurns = 4;
            Assert.NotNull(first.Player.Policy.TableReserve());

            GoldfishCombat.Attack(attacker.Player);

            Assert.True(commanderInPlay.Removed);
            Assert.Empty(attacker.Player.Hand);
            Assert.Equal(1, attacker.CommanderRemovals);
            Assert.Equal(1, attacker.PrecombatCommanderRemovalAttempts);
            Assert.True(firstMana.Tapped);
            Assert.Empty(first.Player.Hand);
            Assert.False(nextMana.Tapped);
            Assert.Contains(1, next.Player.Hand);
        });
    }

    /// <summary>Checks that the response window keeps its answer when the commander cannot threaten combat.</summary>
    [Theory]
    [InlineData(Trigger.Resolution, 0, false, false)]
    [InlineData(Trigger.Resolution, 0, false, true)]
    [InlineData(Trigger.SelfAttack, 1, false, false)]
    [InlineData(Trigger.SelfAttack, 1, false, true)]
    [InlineData(Trigger.SelfAttack, 0, true, false)]
    [InlineData(Trigger.SelfAttack, 0, true, true)]
    public void Attack_DoesNotSpendOnAnInactiveOrUnavailableCommander(Trigger trigger, int minimumCharge, bool tapped, bool stack)
    {
        GoldfishCard commander = Body("Other commander", 3, 2) with
        {
            Effects = [new Effect(EffectKind.Draw, trigger, 1) { MinimumCharge = minimumCharge }],
        };
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander], []);
        decks[0] = Deck([Blank], [Interaction("Destroy target creature."), Island]);
        TableGame game = AttackGame(decks, stack);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent commanderInPlay = Place(attacker, 0);
            commanderInPlay.Tapped = tapped;
            TableGame.Seat defender = game.Seats[0];
            Permanent mana = Prepare(defender, hand: 1, land: 2);
            defender.OwnTurns = 4;

            if (trigger != Trigger.SelfAttack || minimumCharge > 0)
            {
                Assert.Null(defender.Player.Policy.TableReserve());
            }
            GoldfishCombat.Attack(attacker.Player);

            Assert.False(commanderInPlay.Removed);
            Assert.False(mana.Tapped);
            Assert.Contains(1, defender.Player.Hand);
        });
    }

    /// <summary>Verifies that the commander's owner can pay for a legal counter against precombat removal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Attack_CommanderOwnerCountersAnAffordablePrecombatRemoval(bool stack)
    {
        GoldfishCard commander = Body("Recurring commander", 3, 2) with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.EntersOrAttacks, 1)],
        };
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander], [Interaction("Counter target spell."), Island]);
        decks[0] = Deck([Blank], [Interaction("Destroy target creature."), Island]);
        TableGame game = AttackGame(decks, stack);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent commanderInPlay = Place(attacker, 0);
            Permanent counterMana = Prepare(attacker, hand: 1, land: 2);
            TableGame.Seat defender = game.Seats[0];
            Permanent removalMana = Prepare(defender, hand: 1, land: 2);

            GoldfishCombat.Attack(attacker.Player);

            Assert.False(commanderInPlay.Removed);
            Assert.True(commanderInPlay.Tapped);
            Assert.True(counterMana.Tapped);
            Assert.True(removalMana.Tapped);
            Assert.Equal(1, attacker.CounterspellsUsed);
            Assert.Equal(1, attacker.PrecombatCommanderRemovalAttempts);
            Assert.Equal(1, attacker.CoreRemovalCounterspellsUsed);
            Assert.Equal(1, defender.SpellsCountered);
            Assert.Single(attacker.Player.Hand);
        });
    }

    /// <summary>Checks that a protected core permanent prompts a response only from an affordable counter that can target the spell.</summary>
    [Theory]
    [InlineData("Counter target spell.", true, true, true)]
    [InlineData("Counter target spell.", true, false, false)]
    [InlineData("Counter target creature spell.", true, true, false)]
    [InlineData("Counter target spell.", false, true, false)]
    public void Cast_TargetedRemovalAllowsOnlyAnAffordableMatchingCounterOnACorePiece(
        string counterText, bool corePiece, bool untappedMana, bool protectedPiece)
    {
        GoldfishCard piece = Body("Engine", 2, 2);
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [Interaction("Destroy target creature."), Island]);
        decks[0] = Deck([Blank], [piece, Interaction(counterText), Island],
            corePiece ? [new GoldfishCombo([piece.Name, "Partner"])] : []);
        TableGame game = Game(decks);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            TableGame.Seat controller = game.Seats[0];
            Permanent target = Place(controller, 1);
            Permanent counterMana = Prepare(controller, hand: 2, land: 3);
            counterMana.Tapped = !untappedMana;
            Permanent removalMana = Prepare(caster, hand: 1, land: 2);
            Assert.True(caster.Player.Mana.Pay(caster.Player.CostToPay(1, out int tax), tax));

            bool resolved = caster.Player.Cast(1);

            Assert.Equal(!protectedPiece, resolved);
            Assert.Equal(!protectedPiece, target.Removed);
            Assert.Equal(protectedPiece ? 1 : 0, controller.CounterspellsUsed);
            Assert.Equal(protectedPiece ? 1 : 0, caster.SpellsCountered);
            Assert.True(removalMana.Tapped);
            Assert.Empty(caster.Player.Hand);
            if (protectedPiece)
            {
                Assert.True(counterMana.Tapped);
                Assert.Empty(controller.Player.Hand);
            }
            else
            {
                Assert.Contains(2, controller.Player.Hand);
            }
        });
    }

    private const string Rift = "Return target nonland permanent you don't control to its owner's hand."
        + "\nOverload {6}{U} (You may cast this spell for its overload cost. If you do, change \"target\" in its text to \"each.\")";

    [Theory]
    [InlineData("Swords to Plowshares", "Exile target creature. Its controller gains life equal to its power.", "{W}", true)]
    [InlineData("Cyclonic Rift", Rift, "{1}{U}", true)]
    [InlineData("Slip Out the Back", "Put a +1/+1 counter on target creature. It phases out.", "{U}", true)]
    [InlineData("Destroy", "Destroy target creature.", "{U}", false)]
    public void Attack_PriorityBeforeDeclaration_ExposesPaidRemovalOnlyAgainstReadyCommanders(
        string name, string text, string cost, bool ready)
    {
        var commander = Body("Watcher", 3, 2) with { Effects = [new Effect(EffectKind.Draw, Trigger.SelfAttack, 1)] };
        var decks = Create();
        decks[2] = Deck([commander], []);
        int value = cost == "{1}{U}" ? 2 : 1;
        var removal = Assert.Single(Profile(Card(name, "Instant", text, cost, value)).Library, card => card.Name == name);
        decks[1] = Deck([Blank], [removal, cost == "{W}" ? Land : Island]);
        Permanent? target = null;
        Permanent? mana = null;
        bool sawSpell = false;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (seat == 2 && pilot.Depth == 1 && pilot.CurrentStep == GoldfishStackPilot.TurnStep.BeginningOfCombat)
                {
                    Assert.True(mana!.Tapped);
                    Assert.False(target!.Removed);
                    Assert.False(target.Tapped);
                    sawSpell = true;
                }
            },
        };
        pilot.UseTablePolicy();
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            target = new Permanent(commander, 0, ready ? 0 : game.Turn, false, false, commander.Power);
            attacker.Player.CommanderInPlay[0] = true;
            attacker.Player.Board.Add(target);
            mana = Prepare(game.Seats[1], hand: 1, land: 2);
            if (value == 2)
            {
                game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            }
            GoldfishCombat.Attack(attacker.Player);
            Assert.Equal(ready, sawSpell);
            Assert.Equal(ready, mana.Tapped);
            Assert.Equal(!ready, attacker.Player.Board.Contains(target));
            Assert.Equal(!ready, game.Seats[1].Player.Hand.Contains(1));
            Assert.Equal(ready ? 1 : 0, attacker.PrecombatCommanderRemovalAttempts);
        });
    }

    [Fact]
    public void Attack_HexproofResolvesBeforeRemoval_KeepsAttackAndTrigger()
    {
        var commander = Body("Watcher", 3, 2) with { Effects = [new Effect(EffectKind.Draw, Trigger.SelfAttack, 1)] };
        var protection = Assert.Single(Profile(Card("Heroic Intervention", "Instant",
            "Permanents you control gain hexproof and indestructible until end of turn.", "{1}{G}", 2)).Library,
            card => card.Name == "Heroic Intervention");
        var decks = Create();
        decks[2] = Deck([commander], [protection]);
        decks[0] = Deck([Blank], [Interaction("Destroy target creature."), Island]);
        var game = AttackGame(decks, true);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var target = Place(attacker, 0);
            attacker.Player.Hand.Clear();
            attacker.Player.Hand.Add(1);
            attacker.Player.Mana.Float(new Mana(ManaColor.Green, 2));
            var mana = Prepare(game.Seats[0], hand: 1, land: 2);
            GoldfishCombat.Attack(attacker.Player);

            Assert.True(mana.Tapped);
            Assert.True(target.Tapped);
            Assert.False(target.Removed);
            Assert.True(TableProtection.IsActive(attacker.Player, target));
            Assert.Equal(1, attacker.PrecombatCommanderRemovalAttempts);
            Assert.Equal(1, attacker.CoreRemovalHeroicInterventionsUsed);
            Assert.Equal(0, attacker.CoreRemovalCounterspellsUsed);
            Assert.Single(attacker.Player.Hand);
        });
    }

    [Fact]
    public void Attack_DefenderWithAnAttackTrigger_DoesNotReserveOrSpendRemoval()
    {
        var commander = Body("Watcher", 3, 2) with
        {
            HasDefender = true,
            Effects = [new Effect(EffectKind.Draw, Trigger.SelfAttack, 1)],
        };
        var decks = Create();
        decks[2] = Deck([commander], []);
        decks[0] = Deck([Blank], [Interaction("Destroy target creature."), Island]);
        var game = AttackGame(decks, true);
        game.Run(default, attacker =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var target = Place(attacker, 0);
            var defender = game.Seats[0];
            var mana = Prepare(defender, hand: 1, land: 2);
            defender.OwnTurns = 4;
            Assert.Null(defender.Player.Policy.TableReserve());
            GoldfishCombat.Attack(attacker.Player);
            Assert.False(target.Removed);
            Assert.False(mana.Tapped);
        });
    }

    private static TableGame AttackGame(GoldfishDeck[] decks, bool stack)
    {
        if (!stack)
        {
            return Game(decks);
        }
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        pilot.UseTablePolicy();
        return new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
    }

    /// <summary>Installs the permanent on the appropriate seat's battlefield before the response.</summary>
    private static Permanent Place(TableGame.Seat seat, int id)
    {
        GoldfishCard card = seat.Player.Card(id);
        var permanent = new Permanent(card, id, 0, false, false, card.Power);
        seat.Player.Board.Add(permanent);
        if (seat.Player.IsCommander(id))
        {
            seat.Player.CommanderInPlay[id] = true;
        }

        return permanent;
    }
}
