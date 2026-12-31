#nullable enable

using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishActivationAndSearchTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using ScryfallCardData = DeckFlow.Core.Manabase.ScryfallCardData;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises parsed end-step effects against the events of the current turn.</summary>
public sealed class ConditionedEndStepTests
{
    private static readonly GoldfishScript Script = new() { KeepOpeningHand = true, KeepDeckOrder = true };
    private static readonly GoldfishCard Tarfire = Read("Lasting Tarfire", "Enchantment",
        "At the beginning of each end step, if you put a counter on a creature this turn, this enchantment deals 2 damage to each opponent.",
        "{1}{R}", 2);
    private static readonly GoldfishCard Oath = Read("Oath of Chandra", "Legendary Enchantment",
        "When Oath of Chandra enters, it deals 3 damage to target creature an opponent controls.\n"
        + "At the beginning of each end step, if a planeswalker entered the battlefield under your control this turn, Oath of Chandra deals 2 damage to each opponent.",
        "{1}{R}", 2);
    private static readonly GoldfishCard Share = Read("Smuggler's Share", "Enchantment",
        "At the beginning of each end step, draw a card for each opponent who drew two or more cards this turn, then create a Treasure token for each opponent who had two or more lands enter the battlefield under their control this turn.",
        "{2}{W}", 3);
    private static readonly GoldfishCard Artillery = Read("Lux Artillery", "Artifact",
        "Whenever you cast an artifact creature spell, it gains sunburst.\n"
        + "At the beginning of your end step, if there are thirty or more counters among artifacts and creatures you control, this artifact deals 10 damage to each opponent.",
        "{4}", 4);
    private static readonly GoldfishCard Creature = Profile(Card("Fixture creature", "Creature", "", "{0}", 0) with
    {
        Power = "0",
        Toughness = "2",
    }).Library.Single(card => card.Name == "Fixture creature");
    private static readonly GoldfishCard Planeswalker = Profile(Card("Fixture planeswalker", "Planeswalker", "Flash", "{0}", 0) with
    {
        Loyalty = "3",
    }).Library.Single(card => card.Name == "Fixture planeswalker");
    private static readonly GoldfishCard Fetch = Read("Fabled Passage", "Land",
        "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.");
    private static readonly GoldfishCard Ral = Profile(new ScryfallCardData
    {
        Name = "Ral, Monsoon Mage // Ral, Leyline Prodigy",
        Cmc = 2,
        TypeLine = "Legendary Creature // Legendary Planeswalker",
        Layout = "transform",
        CardFaces =
        [
            new ScryfallFaceData
            {
                Name = "Ral, Monsoon Mage", TypeLine = "Legendary Creature — Human Wizard",
                ManaCost = "{1}{R}", Power = "1", Toughness = "3",
                OracleText = "Instant and sorcery spells you cast cost {1} less to cast.\n"
                    + "Whenever you cast an instant or sorcery spell during your turn, flip a coin. If you lose the flip, Ral deals 1 damage to you. "
                    + "If you win the flip, you may exile Ral. If you do, return him to the battlefield transformed under his owner's control.",
            },
            new ScryfallFaceData
            {
                Name = "Ral, Leyline Prodigy", TypeLine = "Legendary Planeswalker — Ral", Loyalty = "2",
                OracleText = "Ral enters with an additional loyalty counter on him for each instant and sorcery spell you've cast this turn.",
            },
        ],
    }).Library.Single(card => card.Name == "Ral, Monsoon Mage // Ral, Leyline Prodigy");

    /// <summary>Tarfire counts this turn's counters placed by its controller, including counters on a rival's creature.</summary>
    [Theory]
    [InlineData(1, 1, 0, 2)]
    [InlineData(1, null, 0, 0)]
    [InlineData(2, null, 0, 0)]
    [InlineData(5, 4, 0, 0)]
    [InlineData(2, 2, 1, 0)]
    [InlineData(1, 1, 1, 0)]
    public void PlayOwnTurn_LastingTarfire_DamagesLivingOpponentsOnlyForControllerCounters(
        int endTurn, int? counterTurn, int counterSeat, int expectedDamage)
    {
        var game = Table([Tarfire], [Creature]);
        var rival = game.Seats[1].Player;
        AssertTableDamage(game, endTurn, _ =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(game.Seats[0].Player, 1);
                PutIntoPlay(rival, 1);
                KnockOut(game.Seats[3]);
            }

            var creature = Assert.Single(rival.Board, permanent => permanent.Creature);
            if (game.Turn == counterTurn)
            {
                GoldfishEffects.AddPowerCounters(game.Seats[counterSeat].Player, creature, 1);
            }

            creature.Tapped = true;
        }, expectedDamage);
    }

    /// <summary>A charge counter on a noncreature artifact does not satisfy Tarfire.</summary>
    [Fact]
    public void PlayOwnTurn_LastingTarfireWithCounterOnNoncreature_DoesNotDealDamage()
    {
        var artifact = Read("Fixture artifact", "Artifact", "", "{0}");
        var game = Table([Tarfire, artifact]);
        var controller = game.Seats[0].Player;
        AssertTableDamage(game, 1, _ =>
        {
            PutIntoPlay(controller, 1);
            PutIntoPlay(controller, 2);
            var permanent = Assert.Single(controller.Board, permanent => permanent.Artifact);

            controller.AddCharge(permanent, 1);

            Assert.Equal(1, permanent.Charge);
        }, 0);
    }

    /// <summary>Infect combat damage satisfies Tarfire for the infect creature's controller.</summary>
    [Fact]
    public void PlayOwnTurn_LastingTarfireAfterInfectCombat_CreditsTheAttackingController()
    {
        var game = Table([Tarfire], [Tarfire]);
        var defender = game.Seats[1];
        var infect = new GoldfishCard.Effect(GoldfishCard.EffectKind.Infect, GoldfishCard.Trigger.Continuous, 1);
        RunThrough(game, 1, active =>
        {
            PutIntoPlay(active.Player, 1);
            PutIntoPlay(defender.Player, 1);
            var attacker = TableTestDecks.AddCreature(active,
                TableTestDecks.Creature("Infect attacker", 2, infect) with { Toughness = 3 });
            var blocker = TableTestDecks.AddCreature(defender,
                TableTestDecks.Creature("Blocker", 1) with { Toughness = 5 });
            // Two more poison counters would be lethal, so the defender blocks.
            defender.Poison = 8;

            TableCombat.Attack(game, active, [attacker]);

            Assert.Equal(-2, blocker.PowerCounters);
            Assert.Contains(blocker, defender.Player.Board);
            double attackerLife = active.Life;
            double defenderLife = defender.Life;

            active.Player.PlayOwnTurn();

            Assert.Equal((attackerLife, defenderLife - 2), (active.Life, defender.Life));
        });
    }

    /// <summary>Tarfire needs a counter on the current turn whether or not the solo game models a pod.</summary>
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 2)]
    public void PlayOwnTurn_LastingTarfireInOneDeckGame_DamagesRivalsOnlyWithCounter(
        bool withBracket, bool putCounter, int expectedDamage)
    {
        var game = Solo([Tarfire, Creature], withBracket);
        var player = game.Player!;
        PutIntoPlay(player, 1);
        PutIntoPlay(player, 2);
        player.StartOwnTurn();
        var creature = Assert.Single(player.Board, permanent => permanent.Creature);
        if (putCounter)
        {
            GoldfishEffects.AddPowerCounters(player, creature, 1);
        }

        creature.Tapped = true;
        AssertSoloDamage(game, expectedDamage);
    }

    /// <summary>Oath checks the controller of a planeswalker entering during the current turn at any seat's end step.</summary>
    [Theory]
    [InlineData(1, 1, 0, 2)]
    [InlineData(1, null, 0, 0)]
    [InlineData(2, 2, 0, 2)]
    [InlineData(2, null, 0, 0)]
    [InlineData(5, 4, 0, 0)]
    [InlineData(2, 2, 1, 0)]
    [InlineData(1, 1, 1, 0)]
    public void PlayOwnTurn_OathOfChandra_DamagesOpponentsOnlyForControllerPlaneswalkerEntry(
        int endTurn, int? entryTurn, int entrySeat, int expectedDamage)
    {
        var game = Table([Oath, Planeswalker], [Planeswalker]);
        AssertTableDamage(game, endTurn, _ =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(game.Seats[0].Player, 1);
            }

            if (game.Turn == entryTurn)
            {
                var entering = game.Seats[entrySeat].Player;
                Assert.True(entering.Cast(entrySeat == 0 ? 2 : 1, free: true));
                Assert.Contains(entering.Board, permanent => permanent.Card.IsPlaneswalker);
            }
        }, expectedDamage);
    }

    /// <summary>Ral returning transformed satisfies Oath without casting a planeswalker spell.</summary>
    [Fact]
    public void PlayOwnTurn_OathOfChandraAfterRalReturnsTransformed_DamagesOpponents()
    {
        var game = Table([Oath, Ral, Read("Fixture instant", "Instant", "", "{0}", 0)], flipRal: true);
        AssertTableDamage(game, 1, active =>
        {
            var player = active.Player;
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);
            var front = Assert.Single(player.Board, permanent => permanent.Id == 2);
            Assert.True(front.Creature);
            Assert.True(player.Cast(3, free: true));
            var back = Assert.Single(player.Board, permanent => permanent.Id == 2);
            Assert.NotSame(front, back);
            Assert.True(back.Card.IsPlaneswalker);
        }, 2);
    }

    /// <summary>Oath's creature-targeting entry line currently leaves the opposing creature in play.</summary>
    [Fact]
    public void Cast_OathOfChandraWithOpposingCreature_LeavesCreatureInPlay()
    {
        var game = Table([Oath], [Creature]);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                var rival = game.Seats[1].Player;
                PutIntoPlay(rival, 1);
                var creature = Assert.Single(rival.Board);
                Assert.True(active.Player.Cast(1, free: true));
                Assert.Same(creature, Assert.Single(rival.Board));
                active.Player.PlayOwnTurn();
            }
        });
    }

    /// <summary>Share pays independently for each opponent meeting the draw or land threshold.</summary>
    [Theory]
    [InlineData(1, 0, false, 0, 0)]
    [InlineData(1, 1, false, 1, 0)]
    [InlineData(1, 0, true, 0, 1)]
    [InlineData(1, 2, false, 2, 0)]
    [InlineData(2, 1, false, 1, 0)]
    public void PlayOwnTurn_SmugglersShare_PaysForEachQualifyingOpponent(
        int endTurn, int drawingOpponents, bool twoLandsEntered, int cards, int treasures)
    {
        var game = Table([Share], twoLandsEntered ? [Land, Land] : []);
        var controller = game.Seats[0].Player;
        RunThrough(game, endTurn, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller, 1);
            }

            if (game.Turn == endTurn)
            {
                for (int seat = 1; seat <= drawingOpponents; seat++)
                {
                    // The active seat takes its regular draw inside PlayOwnTurn.
                    game.Seats[seat].Player.Draw(seat == active.Position ? 1 : 2);
                }

                if (twoLandsEntered)
                {
                    EnterLands(game.Seats[1].Player, 1, 2);
                }

                AssertSharePayout(active, controller, cards, treasures);
            }
            else
            {
                active.Player.PlayOwnTurn();
            }
        });
    }

    /// <summary>One draw or land entry is insufficient, and Share ignores ineligible players or earlier turns.</summary>
    [Theory]
    [InlineData(1, 1, 1, 1, false)]
    [InlineData(1, 1, 0, 2, false)]
    [InlineData(1, 1, 1, 2, true)]
    [InlineData(5, 2, 1, 2, false)]
    public void PlayOwnTurn_SmugglersShareWithIneligibleEvents_GivesNothing(
        int endTurn, int eventTurn, int eventSeat, int count, bool eliminate)
    {
        var game = eventSeat == 0 ? Table([Share, Land, Land]) : Table([Share], [Land, Land]);
        var controller = game.Seats[0].Player;
        RunThrough(game, endTurn, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller, 1);
            }

            if (game.Turn == eventTurn)
            {
                var seat = game.Seats[eventSeat];
                seat.Player.Draw(count);
                EnterLands(seat.Player, eventSeat == 0 ? 2 : 1, count);
                if (eliminate)
                {
                    KnockOut(seat);
                }
            }

            if (game.Turn == endTurn)
            {
                AssertSharePayout(active, controller, 0, 0);
            }
            else
            {
                active.Player.PlayOwnTurn();
            }
        });
    }

    /// <summary>One rival draw on each of two turns never earns a card from Share.</summary>
    [Fact]
    public void PlayOwnTurn_SmugglersShareWithOneRivalDrawPerTurn_GivesNoCard()
    {
        var game = Table([Share]);
        var controller = game.Seats[0].Player;
        RunThrough(game, 2, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller, 1);
                game.Seats[1].Player.Draw(1);
            }

            // On turn two, the rival's regular draw is their only draw.
            AssertSharePayout(active, controller, 0, 0);
        });
    }

    /// <summary>One rival land entry on each of two turns never earns a Treasure from Share.</summary>
    [Fact]
    public void PlayOwnTurn_SmugglersShareWithOneRivalLandPerTurn_GivesNoTreasure()
    {
        var game = Table([Share], [Land, Land]);
        var controller = game.Seats[0].Player;
        var rival = game.Seats[1].Player;
        RunThrough(game, 2, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller, 1);
            }

            EnterLands(rival, game.Turn, 1);
            AssertSharePayout(active, controller, 0, 0);
        });
    }

    /// <summary>Playing Fabled Passage and searching up a basic land counts as two land entries.</summary>
    [Fact]
    public void PlayOwnTurn_SmugglersShareAfterRivalFetchesLand_CreatesOneTreasure()
    {
        var game = Table([Share], [Fetch, .. Enumerable.Repeat(Blank, 7), Land]);
        var controller = game.Seats[0].Player;
        RunThrough(game, 2, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller, 1);
                active.Player.PlayOwnTurn();
                return;
            }

            Assert.Contains(9, active.Player.Library.ToArray());
            int before = controller.Mana.Treasure;
            int hand = controller.Hand.Count;
            active.Player.PlayOwnTurn();

            Assert.Equal(9, Assert.Single(active.Player.Board, permanent => permanent.Land).Id);
            Assert.Equal(hand, controller.Hand.Count);
            Assert.Equal(before + 1, controller.Mana.Treasure);
        });
    }

    /// <summary>Abstract rivals provide neither qualifying draws nor qualifying land entries.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayOwnTurn_SmugglersShareInOneDeckGame_GivesNothing(bool withBracket)
    {
        var game = Solo([Share], withBracket);
        var player = game.Player!;
        PutIntoPlay(player, 1);
        player.StartOwnTurn();
        int hand = player.Hand.Count;
        int treasure = player.Mana.Treasure;

        player.PlayOwnTurn();

        Assert.Equal((hand + 1, treasure), (player.Hand.Count, player.Mana.Treasure));
    }

    /// <summary>Lux Artillery counts supported counters on its controller's artifacts and creatures during its own end step only.</summary>
    [Theory]
    [InlineData(1, 29, 0, 0, 0, 0)]
    [InlineData(1, 30, 0, 0, 0, 10)]
    [InlineData(1, 19, 10, 1, 0, 10)]
    [InlineData(1, 0, 0, 0, 30, 0)]
    [InlineData(2, 30, 0, 0, 0, 0)]
    public void PlayOwnTurn_LuxArtillery_DamagesOpponentsOnlyAtOwnEndStepWithThirtyCounters(
        int endTurn, int charge, int power, int foreshadow, int rivalPower, int expectedDamage)
    {
        var game = Table([Artillery, Creature], [Creature]);
        AssertTableDamage(game, endTurn, _ =>
        {
            var controller = game.Seats[0].Player;
            var rival = game.Seats[1].Player;
            if (game.Turn == 1)
            {
                PutIntoPlay(controller, 1);
                PutIntoPlay(controller, 2);
                PutIntoPlay(rival, 1);
            }

            if (game.Turn == endTurn)
            {
                Assert.Single(controller.Board, permanent => permanent.Id == 1).Charge = charge;
                var creature = Assert.Single(controller.Board, permanent => permanent.Creature);
                GoldfishEffects.AddPowerCounters(controller, creature, power);
                creature.ForeshadowCounters = foreshadow;
                var rivalCreature = Assert.Single(rival.Board, permanent => permanent.Creature);
                GoldfishEffects.AddPowerCounters(rival, rivalCreature, rivalPower);
            }

            Assert.Single(controller.Board, permanent => permanent.Creature).Tapped = true;
            Assert.Single(rival.Board, permanent => permanent.Creature).Tapped = true;
        }, expectedDamage);
    }

    /// <summary>The same Lux Artillery threshold applies against the bracket game's abstract rivals.</summary>
    [Theory]
    [InlineData(29, 0)]
    [InlineData(30, 10)]
    public void PlayOwnTurn_LuxArtilleryInBracketGame_RequiresThirtyCounters(int counters, int expectedDamage)
    {
        var game = Solo([Artillery], withBracket: true);
        var player = game.Player!;
        PutIntoPlay(player, 1);
        player.StartOwnTurn();
        Assert.Single(player.Board).Charge = counters;

        AssertSoloDamage(game, expectedDamage);
    }

    /// <summary>Both unconditioned phrasings currently gain life only on the controller's turn.</summary>
    [Theory]
    [InlineData("your")]
    [InlineData("each")]
    public void PlayOwnTurn_UnconditionedEndStep_GainsLifeOnlyOnControllersTurn(string whoseEndStep)
    {
        var source = Read("Fixture life gain", "Enchantment",
            $"At the beginning of {whoseEndStep} end step, you gain 3 life.", "{0}", 0);
        var game = Table([source]);
        var controller = game.Seats[0];
        RunThrough(game, 2, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller.Player, 1);
            }

            double life = controller.Life;
            active.Player.PlayOwnTurn();

            Assert.Equal(life + (active == controller ? 3 : 0), controller.Life);
        });
    }

    /// <summary>Leaves an end-step effect unmodeled when its condition is unknown.</summary>
    [Theory]
    [InlineData("Fixture unknown condition", "At the beginning of each end step, if you control a Swamp, this enchantment deals 2 damage to each opponent.")]
    [InlineData("Fixture unknown condition", "At the beginning of your end step, if you control a Demon, scry 1 and draw a card. Draw a card.")]
    [InlineData("Fixture unknown condition", "At the beginning of each end step, you gain 3 life if you control a Swamp.")]
    [InlineData("Fixture unknown condition", "At the beginning of your end step, Draw two cards if you control a Demon.")]
    [InlineData("High Score", "At the beginning of your end step, draw a card if you control a creature with the greatest power among creatures on the battlefield.")]
    public void Read_UnknownEndStepCondition_LeavesEffectUnmodeled(string name, string text)
    {
        var card = Read(name, "Enchantment", text);

        Assert.Empty(card.Effects);
    }

    /// <summary>Models draws in sentences separate from an unknown end-step condition.</summary>
    [Theory]
    [InlineData("Unholy Annex", "Enchantment — Room", "draw a card. If you control a Demon, each opponent loses 2 life and you gain 2 life. Otherwise, you lose 2 life.", 1)]
    [InlineData("Mirrodin Besieged", "Enchantment", "draw a card, then discard a card. Then if there are fifteen or more artifact cards in your graveyard, target opponent loses the game.", 1)]
    [InlineData("Kes, Evolving Telepath", "Legendary Creature", "put a time counter on Kes, then draw X cards, where X is the number of time counters on her. Then if she has nine or more time counters on her, sacrifice her.", 2)]
    [InlineData("Braids, Arisen Nightmare", "Legendary Creature", "you may sacrifice an artifact, creature, enchantment, land, or planeswalker. If you do, each opponent may sacrifice a permanent of their choice that shares a card type with it. For each opponent who doesn't, that player loses 2 life and you draw a card.", 1)]
    [InlineData("Fixture unknown condition", "Enchantment", "draw two cards. If you control a Demon, scry 1 and draw a card.", 2)]
    public void Read_UnknownEndStepSentence_PreservesSeparateDraw(string name, string type, string action, int amount)
    {
        var card = Read(name, type, "At the beginning of your end step, " + action);

        var effect = Assert.Single(card.Effects);
        Assert.Equal(GoldfishCard.EffectKind.Draw, effect.Kind);
        Assert.Equal(amount, effect.Amount);
    }

    /// <summary>Records the surviving draw at its original position even when the skipped sentence repeats it.</summary>
    [Fact]
    public void Effects_SkippedEndStepSentence_PreservesRepeatedDrawSpan()
    {
        const string draw = "Draw a card";
        const string ability = "Scry 1 if you control a Demon, then " + draw + ". " + draw + ".";
        int start = ability.LastIndexOf(draw, StringComparison.Ordinal);

        var effects = GoldfishOracle.Effects(new[] { (GoldfishCard.Trigger.EndStep, ability, 0, 0, false) },
            "Fixture repeated draw", false, out var lineIndexes, out var reads);

        Assert.Equal(GoldfishCard.EffectKind.Draw, Assert.Single(effects).Kind);
        Assert.Equal(0, Assert.Single(lineIndexes));
        Assert.Equal((start, start + draw.Length), Assert.Single(reads[0]));
    }

    /// <summary>Credits Slip Out the Back's caster for placing a counter on a rival creature.</summary>
    [Fact]
    public void PlayOwnTurn_SlipOutTheBackOnRivalCreature_CreditsCaster()
    {
        const string name = "Slip Out the Back";
        const string text = "Put a +1/+1 counter on target creature. It phases out.";
        var slip = Read(name, "Instant", text, "{U}", 1);
        var game = Table([Tarfire, slip], [Creature]);
        var controller = game.Seats[0];
        var rival = game.Seats[1];

        AssertTableDamage(game, 1, _ =>
        {
            PutIntoPlay(controller.Player, 1);
            PutIntoPlay(rival.Player, 1);
            var creature = Assert.Single(rival.Player.Board, permanent => permanent.Creature);
            int id = Assert.Single(controller.Player.Hand, id => controller.Player.Card(id).Name == name);
            var interaction = TableRemoval.Profile(text, spell: true, targeted: true, sweeper: false, cardName: name, hasXCost: false);
            var target = new TableRemoval.Target(rival, creature, interaction, controller);

            Assert.True(controller.Player.Cast(id, free: true, target: target));
            Assert.Equal(1, creature.PowerCounters);
            Assert.DoesNotContain(creature, rival.Player.Board);
        }, 2);
    }

    /// <summary>Checks Lux Artillery's threshold when queuing its trigger and again when resolving it.</summary>
    [Theory]
    [InlineData(29, 30)]
    [InlineData(30, 29)]
    public void QueueEndStep_LuxArtilleryRequiresThresholdAtBothChecks(int countersAtQueue, int countersAtResolution)
    {
        var game = Table([Artillery]);
        RunThrough(game, 1, active =>
        {
            var player = active.Player;
            PutIntoPlay(player, 1);
            var artillery = Assert.Single(player.Board, permanent => permanent.Card.Name == Artillery.Name);
            double life = game.Seats[1].Life;
            artillery.Charge = countersAtQueue;

            player.QueueTrigger(GoldfishCard.Trigger.EndStep);
            artillery.Charge = countersAtResolution;
            player.ResolveTriggers();

            Assert.Equal(life, game.Seats[1].Life);
        });
    }

    private static GoldfishCard Read(string name, string type, string text, string? cost = null, int manaValue = 0) =>
        Assert.Single(Profile(Card(name, type, text, cost, manaValue)).Library, card => card.Name == name);

    private static TableGame Table(GoldfishCard[] controller, GoldfishCard[]? rival = null, bool flipRal = false)
    {
        var decks = TableTestDecks.Create();
        for (int seat = 0; seat < decks.Length; seat++)
        {
            decks[seat] = Deck(decks[seat].Commanders.ToArray(), seat == 0 ? controller : seat == 1 ? rival ?? [] : []);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], flipRal ? Script with { CoinFlip = () => true } : Script);
    }

    private static GoldfishGame Solo(GoldfishCard[] opening, bool withBracket)
    {
        var game = new GoldfishGame(Deck([Blank], opening), withBracket ? PodProfile.ForBracket(4) : null, 7, 0, null, Script);
        game.Player!.Open();
        return game;
    }

    private static void RunThrough(TableGame game, int endTurn, Action<TableGame.Seat> play)
    {
        game.Run(default, active =>
        {
            if (game.Turn <= endTurn)
            {
                play(active);
            }
        });
        Assert.True(game.Turn >= endTurn);
    }

    private static void AssertTableDamage(TableGame game, int endTurn, Action<TableGame.Seat> arrange, int expectedDamage)
    {
        var rivals = game.Seats.Skip(1).ToArray();
        RunThrough(game, endTurn, active =>
        {
            arrange(active);
            double[] before = rivals.Select(rival => rival.Life).ToArray();
            active.Player.PlayOwnTurn();
            if (game.Turn == endTurn)
            {
                Assert.Equal(rivals.Select((rival, index) => before[index] - (rival.Loss is null ? expectedDamage : 0)),
                    rivals.Select(rival => rival.Life));
            }
        });
    }

    private static void AssertSoloDamage(GoldfishGame game, int expectedDamage)
    {
        double[] before = game.Rivals.Select(rival => rival.Life).ToArray();

        game.Player!.PlayOwnTurn();

        Assert.Equal(before.Select(life => life - expectedDamage), game.Rivals.Select(rival => rival.Life));
    }

    private static void AssertSharePayout(TableGame.Seat active, GoldfishPlayer controller, int cards, int treasures)
    {
        int hand = controller.Hand.Count;
        int treasure = controller.Mana.Treasure;
        active.Player.PlayOwnTurn();

        int ownDraw = active.Player == controller ? 1 : 0;
        Assert.Equal((hand + ownDraw + cards, treasure + treasures), (controller.Hand.Count, controller.Mana.Treasure));
    }

    private static void EnterLands(GoldfishPlayer player, int firstId, int count)
    {
        for (int id = firstId; id < firstId + count; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }
    }

    private static void KnockOut(TableGame.Seat seat)
    {
        seat.Player.Driver.ChangeLife(-seat.Life, checkForLoss: true);
        Assert.NotNull(seat.Loss);
    }
}
