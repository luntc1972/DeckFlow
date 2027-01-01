using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Scripted removal targeting, timing, and sweeper accounting.</summary>
public sealed class TableRemovalTests
{
    /// <summary>Reads supported target types, qualifiers, costs, and riders.</summary>
    [Theory]
    [InlineData("Destroy target artifact. It can't be regenerated.", (int)TableRemoval.Victims.Artifact, false)]
    [InlineData("Exile target enchantment an opponent controls. Draw a card.", (int)TableRemoval.Victims.Enchantment, true)]
    [InlineData("Destroy target planeswalker you don’t control. You lose 3 life.", (int)TableRemoval.Victims.Planeswalker, false)]
    [InlineData("Destroy target land. Its controller may search their library for a basic land card.", (int)TableRemoval.Victims.Land, false)]
    [InlineData("Exile target nonland permanent. This spell can't be countered.", (int)TableRemoval.Victims.Nonland, true)]
    [InlineData("Exile target permanent (A token is a permanent).", (int)TableRemoval.Victims.Any, true)]
    [InlineData("Exile target creature. That creature's controller draws a card.", (int)TableRemoval.Victims.Creature, true)]
    [InlineData("Destroy target land. That player may search their library for a Forest card.", (int)TableRemoval.Victims.Land, false)]
    [InlineData("Destroy up to one target artifact, enchantment, or creature.",
        (int)(TableRemoval.Victims.Artifact | TableRemoval.Victims.Enchantment | TableRemoval.Victims.Creature), false)]
    [InlineData("Overload {3}{R}\nDestroy target artifact.", (int)TableRemoval.Victims.Artifact, false)]
    [InlineData("Kicker {1}\nDestroy target enchantment.", (int)TableRemoval.Victims.Enchantment, false)]
    [InlineData("Kicker—Sacrifice a creature.\nDestroy target artifact.", (int)TableRemoval.Victims.Artifact, false)]
    [InlineData("Flashback {3}\nExile target artifact.", (int)TableRemoval.Victims.Artifact, true)]
    [InlineData("Cleave {2}{B}\nDestroy target planeswalker.", (int)TableRemoval.Victims.Planeswalker, false)]
    [InlineData("This spell costs {1} less to cast for each artifact you control.\nDestroy target creature.", (int)TableRemoval.Victims.Creature, false)]
    public void ProfilesSupportedTargets(string text, int types, bool exile)
    {
        Assert.Equal(new TableRemoval.Interaction(TableRemoval.Kind.Targeted, (TableRemoval.Victims)types, exile), Removal(text).TableInteraction);
    }

    /// <summary>Preserves the nonartifact restriction when selecting a creature.</summary>
    [Theory]
    [InlineData("Destroy target nonartifact creature.")]
    [InlineData("Destroy up to one target nonartifact creature an opponent controls.")]
    public void ProfilesNonartifactCreature(string text)
    {
        Assert.Equal(
            new TableRemoval.Interaction(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature, Nonartifact: true),
            Removal(text).TableInteraction);
    }

    /// <summary>Leaves restrictions and extra instructions unread when the table cannot model them.</summary>
    [Theory]
    [InlineData("Destroy target tapped creature.")]
    [InlineData("Destroy target nonblack creature.")]
    [InlineData("Destroy target nonwhite creature.")]
    [InlineData("Destroy up to two target creatures.")]
    [InlineData("Destroy target creature and target artifact.")]
    [InlineData("Destroy target creature. Exile target artifact.")]
    [InlineData("Destroy target creature. Its controller may choose a card.")]
    [InlineData("Destroy target creature. Its controller may exile a card.")]
    [InlineData("Destroy target creature. Its controller may destroy a permanent.")]
    [InlineData("Destroy target creature. Its controller may gain control of target land.")]
    [InlineData("Destroy target creature. Each opponent discards a card.")]
    [InlineData("Destroy target creature. Draw a card for each creature that died this turn.")]
    [InlineData("Destroy target creature if you control an artifact.")]
    [InlineData("Destroy all creatures with flying.")]
    [InlineData("Exile all artifacts.")]
    [InlineData("All creatures get -3/-2 until end of turn.")]
    [InlineData("Table interaction deals 3 damage to each creature and each player.")]
    [InlineData("Kicker {1}. Draw a card.\nDestroy target creature.")]
    [InlineData("Table interaction deals X damage to each creature.")]
    [InlineData("All creatures get -X/-X until end of turn.")]
    public void LeavesUnsupportedWordingUnread(string text)
    {
        Assert.Equal(TableRemoval.Kind.Unsupported, Removal(text).TableInteraction.Kind);
    }

    /// <summary>Reads the victim criteria for supported sweepers.</summary>
    [Theory]
    [InlineData("Destroy all creatures. They can't be regenerated.", (int)TableRemoval.Victims.Creature, false, null, false)]
    [InlineData("Exile all creatures. This spell can't be countered.", (int)TableRemoval.Victims.Creature, true, null, false)]
    [InlineData("Destroy all artifacts, creatures, and lands.",
        (int)(TableRemoval.Victims.Artifact | TableRemoval.Victims.Creature | TableRemoval.Victims.Land), false, null, false)]
    [InlineData("Destroy all nonland permanents. Draw a card.", (int)TableRemoval.Victims.Nonland, false, null, false)]
    [InlineData("Table interaction deals 3 damage to each creature.", (int)TableRemoval.Victims.Creature, false, 3, false)]
    [InlineData("All creatures get -2/-2 until end of turn. You lose 3 life.", (int)TableRemoval.Victims.Creature, false, 2, true)]
    public void ProfilesSupportedSweepers(string text, int types, bool exile, int? toughnessLimit, bool reducesToughness)
    {
        Assert.Equal(new TableRemoval.Interaction(TableRemoval.Kind.Sweep, (TableRemoval.Victims)types, exile,
                ToughnessLimit: toughnessLimit, ReducesToughness: reducesToughness),
            Removal(text).TableInteraction);
    }

    /// <summary>Illegal permanents and seats without a legal target are skipped before paying.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HitsHighestThreatLegalTarget(bool strongestSeatHasTarget)
    {
        TableGame game = WithSpell(Removal("Destroy target artifact you don't control."));
        Permanent illegal = Add(game, 0, 20);
        Permanent ownArtifact = Add(game, 2, 40, CardType.Artifact);
        Permanent nextSeatArtifact = Add(game, 3, 3, CardType.Artifact);
        Permanent? firstSeatArtifact = strongestSeatHasTarget ? Add(game, 0, 4, CardType.Artifact) : null;
        Permanent? lowArtifact = strongestSeatHasTarget ? Add(game, 0, 2, CardType.Artifact) : null;

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Permanent land = Prepare(seat);
                Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
                Assert.True(land.Tapped);
                Assert.Empty(seat.Player.Hand);
            }
        });

        Assert.False(illegal.Removed);
        Assert.False(ownArtifact.Removed);
        Assert.Equal(!strongestSeatHasTarget, nextSeatArtifact.Removed);
        if (firstSeatArtifact is not null)
        {
            Assert.True(firstSeatArtifact.Removed);
            Assert.False(lowArtifact!.Removed);
        }
    }

    /// <summary>An illegal removal has no effect on either the sorcery-speed cast or its attempted mana payment.</summary>
    [Fact]
    public void NoLegalTargetKeepsSpellAndMana()
    {
        TableGame game = WithSpell(Removal("Destroy target creature you don't control."));
        Add(game, 2, 10);
        Add(game, 0, 5, CardType.Artifact, isCreature: false);

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Permanent land = Prepare(seat);
                Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
                Assert.Equal(1, Assert.Single(seat.Player.Hand));
                Assert.False(land.Tapped);
                Assert.Equal(1, seat.Player.Mana.Available);
            }
        });
    }

    /// <summary>Even an instant stays in hand when it is another seat's turn.</summary>
    [Fact]
    public void TableRemovalWaitsForItsOwnMainPhase()
    {
        TableGame game = WithSpell(Removal("Destroy target creature."));
        Permanent target = Add(game, 0, 9);

        game.Run(default, seat =>
        {
            if (game.Turn == 2)
            {
                TableGame.Seat caster = game.Seats[2];
                Permanent land = Prepare(caster);
                Assert.Equal(GoldfishCastResult.None, caster.Player.Policy.CastNext());
                Assert.False(land.Tapped);
                Assert.False(target.Removed);
                Assert.Equal(1, Assert.Single(caster.Player.Hand));
            }
        });
    }

    /// <summary>Unsupported targeting appears as unread even when the shared profile recognizes removal.</summary>
    [Fact]
    public void UnsupportedRemovalIsUnreadAtTableOnly()
    {
        GoldfishCard spell = Removal("Destroy target tapped creature.");
        Assert.True(spell.IsTargetedRemoval);
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [spell, Land]);
        Assert.DoesNotContain(spell.Name, decks[2].UnmodelledCardNames);

        TableReport report = TableSimulator.Run(decks, new TableOptions { Games = 100 });

        Assert.Contains(spell.Name, report.Seats[2].UnmodelledCards);
    }

    /// <summary>Table-only removal is castable and counted as covered at the table.</summary>
    [Fact]
    public void CastsAndReportsTableOnlyRemoval()
    {
        GoldfishCard spell = Removal("Destroy up to one target artifact or enchantment. Its controller draws a card.", "Sorcery");
        TableGame game = WithSpell(spell);
        Permanent legal = Add(game, 0, 2, CardType.Enchantment, isCreature: false);
        Permanent illegal = Add(game, 3, 8);

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Prepare(seat);
            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            Assert.True(legal.Removed);
            Assert.False(illegal.Removed);
        });

        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [spell, Land]);
        Assert.Contains(spell.Name, decks[2].UnmodelledCardNames);
        TableReport report = TableSimulator.Run(decks, new TableOptions { Games = 100 });
        Assert.DoesNotContain(spell.Name, report.Seats[2].UnmodelledCards);
    }

    /// <summary>A sweep requires twice the opposing power and removes the caster's commander as part of the batch.</summary>
    [Fact]
    public void SweeperIncludesCasterAndChargesCommanderTax()
    {
        GoldfishCard commander = Spell("Commander", 0) with { IsCreature = true, IsPermanent = true, Power = 3 };
        TableGame game = WithSpell(Removal("Destroy all creatures."), commander);
        Permanent enemy = Add(game, 0, 5);
        Permanent artifact = Add(game, 0, 0, CardType.Artifact, isCreature: false);
        int sweeperId = 1;

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent land = Prepare(seat);
            Assert.True(seat.Player.Cast(0));
            Assert.True(seat.Player.CommanderInPlay[0]);
            Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
            Assert.False(land.Tapped);
            Permanent otherEnemy = Add(game, 3, 1);

            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            Assert.DoesNotContain(sweeperId, seat.Player.Hand);
            Assert.True(land.Tapped);
            Assert.True(enemy.Removed);
            Assert.True(otherEnemy.Removed);
            Assert.False(artifact.Removed);
            Assert.False(seat.Player.CommanderInPlay[0]);
            seat.Player.CostToPay(0, out int tax);
            Assert.Equal(2, tax);
            Assert.Equal(1, seat.CommanderRemovals);
            Assert.Equal(1, seat.SweepersCast);
            Assert.Equal(new[] { 1, 0, 1, 1 }, game.Seats.Select(result => result.SweepersSuffered).ToArray());
        });
    }

    /// <summary>Uses current toughness for both deciding to sweep and removing creatures.</summary>
    [Theory]
    [InlineData("Table interaction deals 3 damage to each creature.")]
    [InlineData("All creatures get -3/-3 until end of turn.")]
    public void ToughnessLimitedSweepValuesAndRemovesOnlyItsVictims(string text)
    {
        TableGame game = WithSpell(Removal(text));
        Permanent own = Add(game, 2, 2, toughness: 3);
        Permanent survivor = Add(game, 0, 10, toughness: 4);

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent land = Prepare(seat);
            Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
            Assert.False(land.Tapped);

            Permanent enemy = Add(game, 3, 4, toughness: 3);
            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            Assert.True(own.Removed);
            Assert.True(enemy.Removed);
            Assert.False(survivor.Removed);
        });
    }

    /// <summary>Unread removal abilities do not keep permanents out of play.</summary>
    [Fact]
    public void CastsPermanentsWithUnreadRemovalWithoutLegalTargets()
    {
        GoldfishDeck profile = Profile(
            Card("Envoy", "Creature — Scout", "When this creature enters, destroy up to one target artifact or enchantment.", "{1}", 1)
                with
            { Power = "2", Toughness = "2" },
            Card("Survey Ship", "Artifact — Spacecraft", "Station\nWhen this spacecraft attacks, destroy target enchantment.", "{1}", 1),
            Card("Warden", "Legendary Creature — Scout", "When this creature enters, destroy target enchantment.", "{1}", 1)
                with
            { Power = "2", Toughness = "2" });
        GoldfishCard creature = profile.Library.Single(card => card.Name == "Envoy");
        GoldfishCard spacecraft = profile.Library.Single(card => card.Name == "Survey Ship");
        GoldfishCard commander = profile.Library.Single(card => card.Name == "Warden");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander], [creature, spacecraft, Land, Land, Land]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

        game.Run(default, seat =>
        {
            if (game.Turn != 1 || seat.Position != 2)
            {
                return;
            }

            seat.Player.Hand.Clear();
            seat.Player.Hand.Add(1);
            seat.Player.Hand.Add(2);
            seat.Player.EnterLand(3, false);
            seat.Player.EnterLand(4, false);
            seat.Player.EnterLand(5, false);

            while (seat.Player.Policy.CastNext() == GoldfishCastResult.Progress)
            {
            }

            Assert.Contains(seat.Player.Board, permanent => permanent.Card == creature);
            Assert.Contains(seat.Player.Board, permanent => permanent.Card == spacecraft);
            Assert.Contains(seat.Player.Board, permanent => permanent.Card == commander);
        });
    }

    private const string SwordsOracle = "Exile target creature. Its controller gains life equal to its power.";

    /// <summary>Checks that the creature exile and life-gain combination requires the supported wording.</summary>
    [Theory]
    [InlineData(SwordsOracle + " Draw a card unless it was tapped.")]
    [InlineData("Exile target creature. Its controller gains life equal to its toughness.")]
    [InlineData("Exile target creature. Its controller gains life equal to its power, then draws a card.")]
    [InlineData("Exile target creature you control, then return it to the battlefield under its owner's control.")]
    [InlineData("Destroy target creature. Its controller creates a 3/3 green Frog Lizard creature token.")]
    [InlineData("Destroy target artifact. Create X 1/1 green Saproling creature tokens, where X is its mana value.")]
    public void Profile_CreatureExileLifeRider_RequiresExactWording(string text)
    {
        var card = Removal(text);

        Assert.NotEqual(SwordsOracle, card.TypedTarget?.Text);
        var game = Scripted();
        var controller = game.Seats[1];
        double before = controller.Life;
        var creature = AddCreature(controller, Creature("Victim", 3));
        if (card.TableInteraction.Kind == TableRemoval.Kind.Targeted)
        {
            new TableRemoval.Target(controller, creature, card.TableInteraction, game.Seats[0]).Resolve();
        }
        Assert.Equal(before, controller.Life);
    }

    /// <summary>Verifies that the production profile recognizes both Swords to Plowshares instructions.</summary>
    [Fact]
    public void Profile_SwordsToPlowshares_ModelsCreatureExileAndLifeGain()
    {
        var card = Removal(SwordsOracle);

        Assert.Equal(SwordsOracle, card.TypedTarget?.Text);
        Assert.Equal(TableRemoval.Kind.Targeted, card.TableInteraction.Kind);
        Assert.Equal(TableRemoval.Victims.Creature, card.TableInteraction.Types);
        Assert.True(card.TableInteraction.Exile);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
    }

    /// <summary>Checks that recognizing exile leaves an unsupported extra instruction marked unread.</summary>
    [Fact]
    public void Profile_ExileWithUnmodeledLine_KeepsPartialCoverage()
    {
        Assert.Equal(GoldfishCardStatus.Partial, Removal(SwordsOracle + "\nUnmodeled bonus.").ReadingStatus);
    }

    /// <summary>Uses the exiled creature's current power and controller for the life-gain rider.</summary>
    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 6)]
    [InlineData(false, 0)]
    [InlineData(true, -2)]
    public void Resolve_CreatureExileLifeRider_GivesCurrentPowerToController(bool reactive, int power)
    {
        var game = WithSpell(Removal(SwordsOracle));
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Prepare(seat);
            var previousController = game.Seats[1];
            var controller = game.Seats[0];
            var victim = Add(game, previousController.Position, 2, toughness: 4);
            previousController.Player.Board.Remove(victim);
            controller.Player.Board.Add(victim);
            victim.TemporaryPower = power - victim.Power;
            double oldLife = controller.Life;
            double casterLife = seat.Life;
            double previousLife = previousController.Life;

            if (reactive)
            {
                Assert.True(TableGame.TryInstantRemoval(seat, controller, victim));
            }
            else
            {
                Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            }

            Assert.True(victim.Removed);
            Assert.DoesNotContain(victim, controller.Player.Board);
            Assert.Equal(oldLife + Math.Max(0, power), controller.Life);
            Assert.Equal(casterLife, seat.Life);
            Assert.Equal(previousLife, previousController.Life);
        });
    }

    /// <summary>Checks that neither exile nor the life-gain rider resolves when the spell is countered.</summary>
    [Fact]
    public void Cast_CounteredCreatureExile_KeepsTargetAndLife()
    {
        var counter = TableAnswerTestDecks.Interaction("Counter target spell.", cost: "{1}");
        // The pod only counters nonwinning spells at mana value five or higher.
        var game = WithSpell(Removal(SwordsOracle) with { ManaValue = 5 }, counter: counter);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Prepare(seat);
            var opponent = game.Seats[0];
            Permanent land = Prepare(opponent);
            Add(game, seat.Position, 12);
            var victim = Add(game, opponent.Position, 6);
            double oldLife = opponent.Life;

            Assert.False(seat.Player.Cast(1));

            Assert.True(land.Tapped);
            Assert.Equal(1, opponent.CounterspellsUsed);
            Assert.False(victim.Removed);
            Assert.Equal(oldLife, opponent.Life);
        });
    }

    /// <summary>Checks that failing to find a creature also leaves life totals unchanged.</summary>
    [Fact]
    public void Cast_NoCreatureTarget_DoesNotChangeLife()
    {
        var game = WithSpell(Removal(SwordsOracle));
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Prepare(seat);
            var controller = game.Seats[0];
            var victim = Add(game, controller.Position, 6);
            controller.Player.RemoveFromBoard(victim);
            double oldLife = controller.Life;

            Assert.False(seat.Player.Cast(1));
            Assert.False(TableGame.TryInstantRemoval(seat, controller, victim));
            Assert.Equal(1, Assert.Single(seat.Player.Hand));
            Assert.Equal(oldLife, controller.Life);
        });
    }

    /// <summary>Checks that solo play does not synthesize a creature target or life-gain event.</summary>
    [Fact]
    public void Cast_SoloCreatureExile_DoesNotInventTargetOrLifeGain()
    {
        var deck = Deck([Blank], [Removal(SwordsOracle)]);
        var player = new GoldfishGame(deck, null, 7, 0, new GoldfishStatistics()).Player!;
        player.Hand.Add(1);
        double life = player.Driver.Life;

        Assert.True(player.Cast(1, free: true));

        Assert.Equal(life, player.Driver.Life);
    }

    private const string RiverRebukeOracle = "Return all nonland permanents target player controls to their owner's hand.";

    /// <summary>Verifies that the printed target-player nonland bounce wording is covered.</summary>
    [Fact]
    public void Profile_TargetPlayerNonlandBounce_FullyReadsSpell()
    {
        GoldfishCard rebuke = Removal(RiverRebukeOracle, "Sorcery");

        Assert.Equal(GoldfishCardStatus.Full, rebuke.ReadingStatus);
        Assert.True(rebuke.TableInteraction.IsSupported);
        Assert.True(GoldfishPolicy.IsHeldAnswer(rebuke));
        Assert.False(Removal("Return all nonland permanents you don't control to their owners' hands.", "Sorcery")
            .TableInteraction.IsSupported);
    }

    /// <summary>Checks that only eligible permanents controlled by the selected player are returned.</summary>
    [Fact]
    public void Cast_TargetPlayerNonlandBounce_ReturnsCardsFromOnlyOneBoard()
    {
        GoldfishDeck[] decks = Create();
        GoldfishCard commander = TableAnswerTestDecks.Body("Opponent commander", 6, 1);
        GoldfishCard creature = TableAnswerTestDecks.Body("Opponent creature", 4, 1);
        GoldfishCard artifact = Spell("Opponent artifact", 1) with { IsPermanent = true, Types = CardType.Artifact };
        decks[0] = Deck([commander], [creature, artifact, Land]);
        decks[2] = Deck([Blank], [Removal(RiverRebukeOracle, "Sorcery"), Land]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent casterLand = Prepare(seat);
            Permanent casterCreature = Add(game, seat.Position, 10);
            Permanent otherCreature = Add(game, 1, 1);
            var opponent = game.Seats[0];
            opponent.Player.Hand.Clear();
            opponent.Player.Hand.AddRange([1, 2]);
            Assert.True(opponent.Player.Cast(0, free: true));
            Assert.True(opponent.Player.Cast(1, free: true));
            Assert.True(opponent.Player.Cast(2, free: true));
            Permanent token = Add(game, 0, 2);
            opponent.Player.EnterLand(3, false);
            Permanent opponentLand = opponent.Player.Board[^1];

            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());

            Assert.True(casterLand.Tapped);
            Assert.Equal([opponentLand], opponent.Player.Board);
            Assert.Equal([1, 2], opponent.Player.Hand);
            Assert.True(token.Removed);
            Assert.False(opponent.Player.CommanderInPlay[0]);
            Assert.Equal(1, opponent.CommanderRemovals);
            Assert.Equal(1, opponent.SweepersSuffered);
            Assert.Equal(1, seat.SweepersCast);
            Assert.False(casterCreature.Removed);
            Assert.False(otherCreature.Removed);
            Assert.Equal(0, game.Seats[1].SweepersSuffered);
        });
    }

    /// <summary>Checks that a successful counter leaves the selected player's board in place.</summary>
    [Fact]
    public void Cast_CounteredTargetPlayerNonlandBounce_LeavesTargetBoardAlone()
    {
        GoldfishCard counter = TableAnswerTestDecks.Interaction("Counter target spell.", cost: "{1}");
        var game = WithSpell(Removal(RiverRebukeOracle, "Sorcery") with { ManaValue = 6 }, counter: counter);

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Prepare(seat);
            Add(game, seat.Position, 12);
            var opponent = game.Seats[0];
            Prepare(opponent);
            Permanent victim = Add(game, 0, 6);

            Assert.False(seat.Player.Cast(1));

            Assert.Equal(1, opponent.CounterspellsUsed);
            Assert.False(victim.Removed);
            Assert.Equal(0, seat.SweepersCast);
            Assert.Equal(0, opponent.SweepersSuffered);
        });
    }

    /// <summary>Verifies that the pilot keeps the bounce spell when there is no worthwhile opposing board.</summary>
    [Fact]
    public void Cast_TargetPlayerNonlandBounceWithNoOpposingBoard_SavesTheSpell()
    {
        var game = WithSpell(Removal(RiverRebukeOracle, "Sorcery"));

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent land = Prepare(seat);
            Add(game, seat.Position, 12);
            game.Seats[0].Player.EnterLand(2, false);

            Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
            Assert.Contains(1, seat.Player.Hand);
            Assert.False(land.Tapped);
            Assert.Equal(0, seat.SweepersCast);
        });
    }

    /// <summary>Creates the profiled removal spell used by the relevant target and resolution fixture.</summary>
    private static GoldfishCard Removal(string text, string type = "Instant") =>
        Profile(Card("Table interaction", type, text, "{1}", 1)).Library.Single(card => card.Name == "Table interaction");

    /// <summary>Builds a fixture deck containing the chosen removal spell.</summary>
    private static TableGame WithSpell(GoldfishCard spell, GoldfishCard? commander = null, GoldfishCard? counter = null)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander ?? Blank], [spell, Land]);
        if (counter is not null)
        {
            decks[0] = Deck([Blank], [counter, Land]);
        }

        return new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });
    }

    /// <summary>Sets up the scripted table state needed before the removal is cast.</summary>
    private static Permanent Prepare(TableGame.Seat seat)
    {
        seat.Player.Hand.Clear();
        seat.Player.Hand.Add(1);
        seat.Player.EnterLand(2, false);
        return seat.Player.Board[^1];
    }

    /// <summary>Places the requested fixture permanent on the selected battlefield.</summary>
    private static Permanent Add(TableGame game, int seat, int power, CardType extraType = CardType.None,
        bool isCreature = true, int? toughness = null)
    {
        var card = new GoldfishCard
        {
            Name = "Permanent",
            Power = power,
            IsPermanent = true,
            IsCreature = isCreature,
            Types = extraType,
            Toughness = toughness,
        };
        var permanent = new Permanent(card, -1, -1, false, false, power);
        game.Seats[seat].Player.Board.Add(permanent);
        return permanent;
    }
}
