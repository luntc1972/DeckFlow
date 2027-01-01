using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ChosenSweepLifeTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks cast forecasts at the pilot's life-payment boundaries.</summary>
public sealed class CastForecastCoverageTests
{
    private static readonly GoldfishCard Island = BasicLand("Island", "U");
    private static readonly GoldfishCard Mountain = BasicLand("Mountain", "R");
    private static readonly GoldfishCard Divination = Read("Divination", "Sorcery", "Draw two cards.", "{2}{U}", 3);
    private static readonly GoldfishCard GalvanicIteration = Read("Galvanic Iteration", "Instant",
        "When you next cast an instant or sorcery spell this turn, copy that spell. "
        + "You may choose new targets for the copy.\nFlashback {1}{U}{R}", "{U}{R}", 2);
    private static readonly GoldfishCard DrawDrain = Read("Draw listener", "Creature",
        "Whenever you draw a card, you lose 1 life.", "{B}", 1, 1, 1);
    private static readonly GoldfishCard SecondDrawDrain = Read("Second-draw listener", "Creature",
        "Whenever you draw your second card each turn, you lose 2 life.", "{B}", 1, 1, 1);
    private static readonly GoldfishCard Emeritus = Read("Archmage Emeritus", "Creature — Human Wizard",
        "Magecraft — Whenever you cast or copy an instant or sorcery spell, draw a card.", "{2}{U}{U}", 4, 2, 2);
    private static readonly GoldfishCard Ornithopter = Read("Ornithopter", "Artifact Creature — Thopter",
        "Flying", "{0}", 0, 0, 2);

    private static readonly GoldfishCard EnterpriseC = Read("U.S.S. Enterprise-C, Time-Tossed", "Legendary Artifact — Spacecraft",
        "When U.S.S. Enterprise-C enters or dies, you may discard your hand. If you do, draw a card for each card discarded this way.\n"
        + "Station\n3+ | Flying", "{5}", 5, 6, 6);
    private static readonly GoldfishCard EnchantmentDrawDrain = Read("Draw-drain enchantment", "Enchantment",
        "Whenever an opponent draws a card, that player loses 2 life.", "{2}{B}{B}", 4) with
    {
        Effects = Sheoldred.Effects.Where(effect => effect.Trigger == Trigger.OpponentDraws).ToArray(),
    };
    private static readonly GoldfishCard[] EnterpriseSweepOpening =
        [Sweep("Damnation"), Swamp, Swamp, Swamp, Swamp, EnterpriseC, Island, Mountain];

    /// <summary>Forecasts one Sheoldred trigger when Divination can draw only one card.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithOneCardLeftAndSheoldred_BudgetsOneDraw(int life)
    {
        RunSpell(Divination, 0, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Draw(player.Library.Length - 1);
            game.Seats[0].Player.Resolve(1);
            caster.Life = life;

            Assert.Equal(2, GoldfishCastForecast.LifeLoss(player, 1));
            if (life == 2)
            {
                AssertHeld(caster);
                Assert.Equal(1, player.Library.Length);
                Assert.Null(caster.Loss);
                return;
            }

            player.Policy.CastNext();
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(0, player.Library.Length);
            Assert.Equal(TableLossCause.EmptyLibrary, caster.Loss?.Cause);
            Assert.Equal(3, caster.Life);
        }, Sheoldred);
    }

    /// <summary>Reserves two draw triggers when Flame of Anor has no removal target.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithFlameOfAnorDrawMode_BudgetsBothDraws(int life)
    {
        var flame = Read("Flame of Anor", "Instant",
            "Choose one. If you control a Wizard as you cast this spell, you may choose two instead.\n"
            + "• Target player draws two cards.\n• Destroy target artifact.\n• Flame of Anor deals 5 damage to target creature.",
            "{1}{U}{R}", 3);
        RunTable([flame, Island, Mountain, Swamp, DrawDrain], 3, (_, caster) =>
        {
            caster.Player.Resolve(5);
            AssertLifeBoundary(caster, life, loss: 2, draws: 2);
        });
    }

    /// <summary>Reserves life for all five cards drawn by Will of the Jeskai.</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public void CastNext_WithHandExchangeAndSheoldred_BudgetsTheReplacementHand(int life)
    {
        var exchange = Read("Will of the Jeskai", "Sorcery",
            "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n"
            + "• Each player may discard their hand and draw five cards.\n"
            + "• Each instant and sorcery card in your graveyard gains flashback until end of turn. "
            + "The flashback cost is equal to its mana cost.", "{3}{R}", 4);
        RunSpell(exchange, 1, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            AssertLifeBoundary(caster, life, loss: 10, draws: 5);
            if (life == 11)
            {
                Assert.Equal(5, caster.Player.Hand.Count);
            }
        }, Sheoldred);
    }

    /// <summary>Excludes a swept Sheoldred from the cost of draws triggered by the sweep.</summary>
    [Fact]
    public void CastNext_WithSheoldredSweptBeforeDeathDraw_CastsAtTwoLife()
    {
        var listener = Read("Death listener", "Creature",
            "Whenever another creature you control dies, you draw a card and you lose 1 life.", "{B}", 1, 1, 1);
        RunTable([Sweep("Damnation"), Swamp, Swamp, Swamp, Swamp, listener], 4, (game, caster) =>
        {
            caster.Player.Resolve(6);
            var ally = AddCreature(caster, Read("Own ally", "Creature", "", "{B}", 1, 1, 1));
            var rival = game.Seats[0];
            rival.Player.Resolve(1);
            var sheoldred = Assert.Single(rival.Player.Board, permanent => permanent.Card.Name == Sheoldred.Name);

            AssertLifeBoundary(caster, 2, loss: 1, draws: 1);
            Assert.DoesNotContain(ally, caster.Player.Board);
            Assert.DoesNotContain(sheoldred, rival.Player.Board);
        }, Sheoldred);
    }

    /// <summary>Holds a lethal sweep and casts it once the pilot can survive both replacement draws.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void CastNext_WithEnterpriseCAndSurvivingDrawDrain_BudgetsTheDeathExchange(int life)
    {
        RunTable(EnterpriseSweepOpening, 4, (game, caster) =>
        {
            PrepareEnterpriseSweep(game, caster);

            AssertLifeBoundary(caster, life, loss: 4, draws: 2);
        }, EnchantmentDrawDrain);
    }

    /// <summary>Removes Sheoldred before Enterprise-C draws its replacement hand.</summary>
    [Fact]
    public void CastNext_WithEnterpriseCAndSheoldredSweptTogether_ExchangesWithoutLifeLoss()
    {
        RunTable(EnterpriseSweepOpening, 4, (game, caster) =>
        {
            var ship = PrepareEnterpriseSweep(game, caster);
            GoldfishPlayer player = caster.Player;
            int librarySize = player.Library.Length;
            caster.Life = 1;

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Null(caster.Loss);
            Assert.Equal(1, caster.Life);
            Assert.DoesNotContain(ship, player.Board);
            Assert.DoesNotContain(game.Seats[0].Player.Board, permanent => permanent.Card.Name == Sheoldred.Name);
            Assert.Equal(librarySize - 2, player.Library.Length);
            Assert.Equal(2, player.Hand.Count);
            Assert.DoesNotContain(7, player.Hand);
            Assert.DoesNotContain(8, player.Hand);
        }, Sheoldred);
    }

    /// <summary>Exchanges the hand at one life after the sweep removes the rival discard listener.</summary>
    [Fact]
    public void CastNext_WithEnterpriseCAndRivalDiscardDrainSweptTogether_ExchangesWithoutLifeLoss()
    {
        var listener = Read("Discard listener", "Creature",
            "Whenever an opponent discards a card, that player loses 2 life.", "{B}", 1, 1, 1) with
        {
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.AnyCardDiscarded, 2)],
        };
        RunTable(EnterpriseSweepOpening, 4, (game, caster) =>
        {
            var ship = PrepareEnterpriseSweep(game, caster);

            AssertLifeBoundary(caster, 1, loss: 0, draws: 2);
            Assert.DoesNotContain(ship, caster.Player.Board);
            Assert.DoesNotContain(game.Seats[0].Player.Board, permanent => permanent.Card.Name == listener.Name);
            Assert.Equal(2, caster.Player.Hand.Count);
            Assert.DoesNotContain(7, caster.Player.Hand);
            Assert.DoesNotContain(8, caster.Player.Hand);
        }, listener);
    }

    /// <summary>Leaves an uncharged Enterprise-C and the original hand intact after a creature sweep.</summary>
    [Fact]
    public void CastNext_WithUnchargedEnterpriseC_LeavesShipAndHandIntact()
    {
        RunTable(EnterpriseSweepOpening, 4, (game, caster) =>
        {
            var ship = PrepareEnterpriseSweep(game, caster, charge: 0);

            AssertLifeBoundary(caster, 1, loss: 0, draws: 0);
            Assert.Contains(ship, caster.Player.Board);
            Assert.Equal(new[] { 7, 8 }, caster.Player.Hand.ToArray());
        }, EnchantmentDrawDrain);
    }

    /// <summary>Budgets the death exchange when a sweep destroys an uncharged Enterprise-C as an artifact.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void CastNext_WithUnchargedEnterpriseCDestroyedBySweep_BudgetsTheDeathExchange(int life)
    {
        var sweep = Read("Artifact and creature sweep", "Sorcery", "Destroy all artifacts and creatures.", "{2}{B}{B}", 4);
        RunTable([sweep, .. EnterpriseSweepOpening[1..]], 4, (game, caster) =>
        {
            PrepareEnterpriseSweep(game, caster, charge: 0);

            AssertLifeBoundary(caster, life, loss: 4, draws: 2);
        }, EnchantmentDrawDrain);
    }

    /// <summary>Keeps the original hand when exchanging it would discard a combo piece.</summary>
    [Fact]
    public void CastNext_WithEnterpriseCAndComboPieceInHand_KeepsTheOriginalHand()
    {
        var oracle = Read("Thassa's Oracle", "Creature — Merfolk Wizard", "", "{U}{U}", 2, 1, 3);
        var consultation = Read("Demonic Consultation", "Instant", "", "{B}", 1);
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [EnchantmentDrawDrain]);
        decks[2] = Deck([Blank], [.. EnterpriseSweepOpening[..6], oracle, Mountain, consultation],
            new GoldfishCombo([oracle.Name, consultation.Name]));
        RunFirstTurn(decks, (game, caster) =>
        {
            PrepareMana(caster.Player, 4);
            var ship = PrepareEnterpriseSweep(game, caster);
            Assert.True(caster.Player.Policy.IsPiece(7));

            AssertLifeBoundary(caster, 1, loss: 0, draws: 0);
            Assert.DoesNotContain(ship, caster.Player.Board);
            Assert.Equal(new[] { 7, 8 }, caster.Player.Hand.ToArray());
        });
    }

    /// <summary>Exiles a charged Enterprise-C without exchanging the hand.</summary>
    [Fact]
    public void CastNext_WithEnterpriseCExiledBySweep_KeepsTheOriginalHand()
    {
        var judgment = Read("Final Judgment", "Sorcery", "Exile all creatures.", "{4}{W}{W}", 6);
        var plains = BasicLand("Plains", "W");
        RunTable([judgment, plains, plains, Swamp, Swamp, Swamp, Swamp, EnterpriseC, Island, Mountain], 6, (game, caster) =>
        {
            var ship = PrepareEnterpriseSweep(game, caster, shipId: 8);

            AssertLifeBoundary(caster, 1, loss: 0, draws: 0);
            Assert.DoesNotContain(ship, caster.Player.Board);
            Assert.DoesNotContain(8, caster.Player.Graveyard);
            Assert.Equal(new[] { 9, 10 }, caster.Player.Hand.ToArray());
        }, EnchantmentDrawDrain);
    }

    /// <summary>Budgets the queued death draw separately from the two-card exchange.</summary>
    [Fact]
    public void CastNext_WithEnterpriseCAndDeathDraw_ForecastMatchesResolvedLoss()
    {
        var listener = Read("Death-draw enchantment", "Enchantment",
            "Whenever a creature you control dies, draw a card.", "{B}", 1);
        RunTable([.. EnterpriseSweepOpening, listener], 4, (game, caster) =>
        {
            PrepareEnterpriseSweep(game, caster);
            Assert.Equal(9, caster.Player.TopCard);
            caster.Player.RemoveTop();
            caster.Player.Resolve(9);
            const int life = 7;
            caster.Life = life;
            int forecast = GoldfishCastForecast.LifeLoss(caster.Player, 1);

            AssertLifeBoundary(caster, life, loss: 6, draws: 3);
            Assert.Equal(3, caster.Player.Hand.Count);
            Assert.Equal(life - caster.Life, forecast);
        }, EnchantmentDrawDrain);
    }

    /// <summary>Counts the extra magecraft draw from Stella's copy of the third spell.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void CastNext_WithUntappedStellaOnThirdSpell_BudgetsTheCopy(int life)
    {
        RunWithStella(GalvanicIteration, (caster, copier) =>
        {
            AssertLifeBoundary(caster, life, loss: 4, draws: 2);
            Assert.Equal(life == 5, copier.Tapped);
        });
    }

    /// <summary>Counts both the original and copied Divination's resolution draws in the forecast.</summary>
    [Fact]
    public void CastNext_WithStellaCopyingDivination_ForecastMatchesResolvedLoss()
    {
        RunWithStella(Divination, (caster, _) =>
        {
            const int life = 13;
            caster.Life = life;
            int forecast = GoldfishCastForecast.LifeLoss(caster.Player, 1);

            AssertLifeBoundary(caster, life, loss: 12, draws: 6);
            Assert.Equal(life - caster.Life, forecast);
        });
    }

    /// <summary>Budgets the magecraft and resolution draws of Divination and Stella's copy.</summary>
    [Theory]
    [InlineData(12)]
    [InlineData(13)]
    public void CastNext_WithStellaCopyingDivination_BudgetsAllSixDraws(int life)
    {
        RunWithStella(Divination, (caster, _) => AssertLifeBoundary(caster, life, loss: 12, draws: 6));
    }

    /// <summary>Budgets Divination's delayed copy draws without any magecraft listeners.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    public void CastNext_WithGalvanicIterationCopyingDivination_BudgetsAllFourDraws(int life)
    {
        RunTable([Divination, Island, Mountain, Swamp, GalvanicIteration], 3, (game, caster) =>
        {
            caster.Player.Hand.Add(5);
            Assert.True(caster.Player.Cast(5, free: true));
            game.Seats[0].Player.Resolve(1);

            AssertLifeBoundary(caster, life, loss: 8, draws: 4);
        }, Sheoldred);
    }

    /// <summary>Budgets Valakut Awakening's draw plus one for each land it bottoms.</summary>
    [Theory]
    [InlineData(3, 6)]
    [InlineData(3, 7)]
    [InlineData(1, 3)]
    public void CastNext_WithValakutAwakening_BudgetsReplacementDraws(int landsInHand, int life)
    {
        var awakening = Read("Valakut Awakening // Valakut Stoneforge", "Instant",
            "Put any number of cards from your hand on the bottom of your library, then draw that many cards plus one.",
            "{2}{R}", 3);
        RunTable([awakening, Mountain, Swamp, Swamp, Island, Island, Island], 3, (game, caster) =>
        {
            for (int id = 5; id < 5 + landsInHand; id++)
            {
                caster.Player.Hand.Add(id);
            }

            game.Seats[0].Player.Resolve(1);

            AssertLifeBoundary(caster, life, loss: 2 * landsInHand, draws: landsInHand, cardsBottomed: landsInHand - 1);
        }, Sheoldred);
    }

    /// <summary>Budgets Uthros Research Craft's draw only for artifact casts at three or more charge.</summary>
    [Theory]
    [InlineData(3, true, 2, 1)]
    [InlineData(3, true, 3, 1)]
    [InlineData(2, true, 2, 0)]
    [InlineData(3, false, 2, 0)]
    public void CastNext_WithUthrosResearchCraft_BudgetsOnlyChargedArtifactDraws(int charge, bool artifact, int life, int draws)
    {
        var craft = Read("Uthros Research Craft", "Artifact — Spacecraft",
            "Station\n3+ | Whenever you cast an artifact spell, draw a card. Put a charge counter on this Spacecraft.\n"
            + "12+ | Flying\nThis Spacecraft gets +1/+0 for each artifact you control.", "{2}{U}", 3, 0, 8);
        var spell = artifact ? Ornithopter : Read("Merfolk of the Pearl Trident", "Creature — Merfolk", "", "{U}", 1, 1, 1);
        RunTable([spell, Island, craft], 1, (game, caster) =>
        {
            caster.Player.Resolve(3, charge: charge);
            game.Seats[0].Player.Resolve(1);

            AssertLifeBoundary(caster, life, loss: 2 * draws, draws: draws);
        }, Sheoldred);
    }

    /// <summary>Counts a magecraft draw for Radstorm and for each of its storm copies.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void CastNext_WithRadstormAfterTwoSpells_BudgetsBothStormCopies(int life)
    {
        var radstorm = Read("Radstorm", "Instant",
            "Storm (When you cast this spell, copy it for each spell cast before it this turn.)\n"
            + "Proliferate. (Choose any number of permanents and/or players, then give each another counter of each kind already there.)",
            "{3}{U}", 4);
        RunTable([radstorm, Island, Swamp, Swamp, Swamp, Emeritus, Ornithopter, Ornithopter], 4, (game, caster) =>
        {
            caster.Player.Resolve(6);
            CastSetupSpells(caster.Player, 7, 8);
            game.Seats[0].Player.Resolve(1);

            AssertLifeBoundary(caster, life, loss: 6, draws: 3);
        }, Sheoldred);
    }

    /// <summary>Counts the draw from Chandra's emblem in addition to the resolving spell's draws.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void CastNext_WithChandraDrawEmblem_BudgetsTheCastDraw(int life)
    {
        var chandra = Read("Chandra, Chill of Compliance", "Legendary Planeswalker — Chandra",
            "+1: Surveil 1. If you put a noncreature, nonland card into your graveyard this way, put that card into your hand.\n"
            + "+1: Add {U}. Spend this mana only to cast a noncreature spell.\n"
            + "−X: Tap target artifact or creature. Put X stun counters on it.\n"
            + "−6: You get an emblem with \"Whenever you cast a spell, draw a card.\"",
            "{1}{U}{U}", 3);
        RunTable([Divination, Island, Swamp, Swamp, chandra], 3, (game, caster) =>
        {
            caster.Player.Resolve(5);
            var walker = Assert.Single(caster.Player.Board, permanent => permanent.Card.Name == chandra.Name);
            walker.LoyaltyCounters = 7;
            caster.Player.ActivateCardModels();
            Assert.Equal(1, walker.LoyaltyCounters);
            game.Seats[0].Player.Resolve(1);

            AssertLifeBoundary(caster, life, loss: 6, draws: 3);
        }, Sheoldred);
    }

    /// <summary>Uses the caster's second-draw listener when Divination crosses that threshold.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithOwnSecondDrawListener_BudgetsTheTriggeredLoss(int life)
    {
        RunTable([Divination, Island, Swamp, Swamp, SecondDrawDrain], 3, (_, caster) =>
        {
            caster.Player.Resolve(5);
            caster.Player.Draw(1);

            AssertLifeBoundary(caster, life, loss: 2, draws: 2);
        });
    }

    /// <summary>Counts one rival reaction when a two-card draw crosses the second-draw threshold.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithRivalSecondDrawListener_BudgetsExactlyOneDrain(int life)
    {
        var listener = Creature("Rival second-draw listener", 1,
            new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentSecondDraw, 2));
        RunSpell(Divination, 1, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);

            AssertLifeBoundary(caster, life, loss: 2, draws: 2);
        }, listener);
    }

    /// <summary>Budgets a living draw listener while disregarding Sheoldred on an eliminated seat.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithEliminatedSheoldred_OnlyBudgetsTheLivingDrawListener(int life)
    {
        RunTable([Divination, Island, Swamp, Swamp, DrawDrain], 3, (game, caster) =>
        {
            caster.Player.Resolve(5);
            var eliminated = game.Seats[0];
            eliminated.Player.Resolve(1);
            eliminated.Life = 0;
            eliminated.Loss = new(TableLossCause.Combat, null, 0);

            AssertLifeBoundary(caster, life, loss: 2, draws: 2);
        }, Sheoldred);
    }

    /// <summary>Reserves life for the defender's own death reaction before sacrificing to Flare.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Cast_WithFlareSacrificeReaction_CountersOnlyWhenDefenderSurvives(int life)
    {
        var threat = Read("Colossal Dreadmaw", "Creature — Dinosaur", "Trample", "{4}{G}{G}", 6, 6, 6);
        var flare = Read("Flare of Denial", "Instant",
            "You may sacrifice a nontoken blue creature rather than pay this spell's mana cost.\nCounter target spell.",
            "{1}{U}{U}", 3);
        var victim = Read("Merfolk of the Pearl Trident", "Creature — Merfolk", "", "{U}", 1, 1, 1);
        var listener = Read("Sacrifice listener", "Creature",
            "Whenever another creature you control dies, you draw a card and you lose 2 life.", "{B}", 1, 1, 1);
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([threat], []);
        decks[0] = Deck([Blank], [flare, victim, listener]);
        RunFirstTurn(decks, (game, caster) =>
        {
            AddCreature(caster, Creature("Previous threat", 7));
            var defender = game.Seats[0];
            PrepareMana(defender.Player, 0);
            defender.Player.Resolve(2);
            defender.Player.Resolve(3);
            defender.Life = life;
            Action assertUnspent = CaptureResources(defender);
            int librarySize = defender.Player.Library.Length;

            bool resolved = caster.Player.Cast(0, free: true);
            if (life == 2)
            {
                Assert.True(resolved);
                assertUnspent();
                Assert.Equal(librarySize, defender.Player.Library.Length);
                Assert.Equal(0, defender.CounterspellsUsed);
                return;
            }

            Assert.False(resolved);
            Assert.DoesNotContain(1, defender.Player.Hand);
            Assert.DoesNotContain(defender.Player.Board, permanent => permanent.Id == 2);
            Assert.Equal(librarySize - 1, defender.Player.Library.Length);
            Assert.Equal(1, defender.CounterspellsUsed);
            Assert.Equal(1, defender.Life);
            Assert.Null(defender.Loss);
        });
    }

    [Fact]
    public void CanPayForLifeDraw_DrawListenerMakesPaymentLethal_RejectsOptionalDraw()
    {
        var listener = Read("Draw listener", "Creature",
            "Whenever you draw a card, you draw a card and you lose 2 life.", "{B}", 1, 1, 1);
        var reaction = Assert.Single(listener.Effects);
        Assert.Equal(Trigger.CardDrawn, reaction.Trigger);
        Assert.Equal(2, reaction.DrawLifeLoss);

        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [listener, .. Enumerable.Repeat(Land, 8)]);
        RunFirstTurn(decks, (game, _) =>
        {
            var defender = game.Seats[0];
            defender.Life = 3;
            Assert.True(defender.Player.CanPayForLifeDraw(1));

            AddCreature(defender, listener);

            Assert.False(defender.Player.CanPayForLifeDraw(1));
        });
    }

    [Fact]
    public void Cast_FlareSacrificeMakesTokenWithLethalEntryReaction_LeavesSpellUncountered()
    {
        var threat = Read("Colossal Dreadmaw", "Creature — Dinosaur", "Trample", "{4}{G}{G}", 6, 6, 6);
        var flare = Read("Flare of Denial", "Instant",
            "You may sacrifice a nontoken blue creature rather than pay this spell's mana cost.\nCounter target spell.",
            "{1}{U}{U}", 3);
        var victim = Read("Merfolk of the Pearl Trident", "Creature — Merfolk", "", "{U}", 1, 1, 1);
        var maker = Creature("Death token maker", 1, new Effect(EffectKind.Tokens, Trigger.OtherCreatureDies, 1, TokenPower: 1));
        var listener = Creature("Death and entry listener", 1,
            new(EffectKind.LifeLoss, Trigger.OtherCreatureDies, 1),
            new(EffectKind.LifeLoss, Trigger.OtherCreatureEnters, 2));

        GoldfishDeck[] decks = Create();
        decks[2] = Deck([threat], []);
        decks[0] = Deck([Blank], [flare, victim, maker, listener]);
        RunFirstTurn(decks, (game, caster) =>
        {
            AddCreature(caster, Creature("Previous threat", 7));
            var defender = game.Seats[0];
            PrepareMana(defender.Player, 0);
            defender.Player.Resolve(2);
            defender.Player.Resolve(3);
            defender.Player.Resolve(4);
            defender.Life = 3;
            Action assertUnspent = CaptureResources(defender);

            Assert.True(caster.Player.Cast(0, free: true));

            assertUnspent();
            Assert.Equal(0, defender.CounterspellsUsed);
            Assert.Equal(3, defender.Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DuringGrandAbolisherControllerTurn_BlocksOpposingSpellAndCounter(bool hasAbolisher)
    {
        var threat = Read("Colossal Dreadmaw", "Creature — Dinosaur", "Trample", "{4}{G}{G}", 6, 6, 6);
        var abolisher = Read("Grand Abolisher", "Creature — Human Cleric",
            "During your turn, your opponents can't cast spells or activate abilities of artifacts, creatures, or enchantments.",
            "{W}{W}", 2, 2, 2);
        var counter = Read("Fixture counter", "Instant", "Counter target spell.", "{1}", 1);
        var instant = Spell("Fixture instant", 0) with { Types = CardType.Instant, IsInstantSpeed = true };
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([threat], [abolisher]);
        decks[0] = Deck([Blank], [counter, Land, instant]);

        RunFirstTurn(decks, (_, caster) =>
        {
            AddCreature(caster, Creature("Previous threat", 7));
            if (hasAbolisher)
            {
                caster.Player.Resolve(1);
            }

            var defender = caster.Game.Seats[0];
            PrepareMana(defender.Player, 1);
            defender.Player.Hand.Add(3);
            Assert.Equal(!hasAbolisher, defender.Player.Cast(3));
            Assert.Equal(hasAbolisher, caster.Player.Cast(0, free: true));

            Assert.Equal(hasAbolisher ? 0 : 1, defender.CounterspellsUsed);
            Assert.Equal(hasAbolisher, defender.Player.Hand.Contains(1));
        });
    }

    /// <summary>Reserves Lotho's second-spell payment before spending mana on either combo piece.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CheckCombo_WithLothoAndTwoPendingPieces_BudgetsTheSecondCast(int life)
    {
        var horror = Read("Hullbreaker Horror", "Creature — Kraken Horror",
            "Flash\nThis spell can't be countered.\nWhenever you cast a spell, choose up to one —\n"
            + "• Return target spell you don't control to its owner's hand.\n"
            + "• Return target nonland permanent to its owner's hand.", "{5}{U}{U}", 7, 7, 8);
        var ring = Read("Sol Ring", "Artifact", "{T}: Add {C}{C}.", "{1}", 1);
        var vault = Read("Mana Vault", "Artifact",
            "Mana Vault doesn't untap during your untap step.\n"
            + "At the beginning of your upkeep, you may pay {4}. If you do, untap Mana Vault.\n"
            + "At the beginning of your draw step, if Mana Vault is tapped, it deals 1 damage to you.\n"
            + "{T}: Add {C}{C}{C}.", "{1}", 1);
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [ring, Swamp, Swamp, vault, horror, LothoCard],
            new GoldfishCombo([horror.Name, ring.Name, vault.Name]));
        RunFirstTurn(decks, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            PrepareMana(player, 2);
            player.Hand.Add(4);
            player.Resolve(5);
            player.Resolve(6);
            caster.Life = life;
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CheckCombo();
            if (life == 1)
            {
                assertUnspent();
                Assert.Equal(0, player.SpellsCastThisTurn);
                Assert.Null(game.Winner);
                return;
            }

            Assert.Same(caster, game.Winner);
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Empty(player.Hand);
            Assert.Equal(1, caster.Life);
        });
    }

    /// <summary>Carries the ritual's magecraft draw into the follow-up's second-draw forecast.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void CastNext_WithRitualDrawBeforeCreatureDraw_BudgetsTheSecondDraw(int life)
    {
        var rager = Read("Phyrexian Rager", "Creature — Phyrexian Horror",
            "When this creature enters, you draw a card and you lose 1 life.", "{2}{B}", 3, 2, 2);
        RunTable([rager, Swamp, Ritual, Emeritus, SecondDrawDrain], 1, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Hand.Add(3);
            player.Resolve(4);
            player.Resolve(5);

            AssertLifeBoundary(caster, life, loss: 3, draws: 2);
            Assert.Equal(life == 3, player.Hand.Contains(3));
            Assert.Equal(life == 3 ? 0 : 2, player.SpellsCastThisTurn);
        });
    }

    private static GoldfishPlayer.Permanent PrepareEnterpriseSweep(TableGame game, TableGame.Seat caster,
        int shipId = 6, int charge = 3)
    {
        var rival = game.Seats[0];
        rival.Player.Resolve(1);
        // A 6-power Enterprise-C needs at least 12 opposing power for the policy to consider a sweep.
        AddCreature(rival, Read("Sweep target", "Creature", "", "{8}", 8, 12, 12));

        GoldfishPlayer player = caster.Player;
        player.Hand.Clear();
        while (player.Library.Length > 0 && player.TopCard <= shipId + 2)
        {
            player.RemoveTop();
        }
        player.Resolve(shipId, charge: charge);
        player.Hand.Add(1);
        player.Hand.Add(shipId + 1);
        player.Hand.Add(shipId + 2);
        return Assert.Single(player.Board, permanent => permanent.Id == shipId);
    }

    private static void RunWithStella(GoldfishCard spell, Action<TableGame.Seat, GoldfishPlayer.Permanent> verify)
    {
        var stella = Read("Stella Lee, Wild Card", "Legendary Creature — Human Rogue",
            "Whenever you cast your second spell each turn, exile the top card of your library. "
            + "Until the end of your next turn, you may play that card.\n"
            + "{T}: Copy target instant or sorcery spell you control. You may choose new targets for the copy. "
            + "Activate only if you've cast three or more spells this turn.", "{1}{U}{R}", 3, 2, 4);

        RunTable([spell, Island, Mountain, Swamp, Emeritus, Ornithopter, Ornithopter], 3, (game, caster) =>
        {
            caster.Player.Resolve(5);
            var copier = AddCreature(caster, stella);
            CastSetupSpells(caster.Player, 6, 7);
            game.Seats[0].Player.Resolve(1);
            verify(caster, copier);
        }, Sheoldred);
    }

    private static void RunFirstTurn(GoldfishDeck[] decks, Action<TableGame, TableGame.Seat> verify)
    {
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool verified = false;
        game.Run(default, caster =>
        {
            if (game.Turn == 1 && caster == game.Seats[2])
            {
                verify(game, caster);
                verified = true;
            }
        });
        Assert.True(verified);
    }

    private static void CastSetupSpells(GoldfishPlayer player, int first, int second)
    {
        player.Hand.Add(first);
        player.Hand.Add(second);
        Assert.True(player.Cast(first, free: true));
        Assert.True(player.Cast(second, free: true));
        Assert.Equal(2, player.SpellsCastThisTurn);
    }

    private static void AssertLifeBoundary(TableGame.Seat caster, int life, int loss, int draws, int cardsBottomed = 0)
    {
        caster.Life = life;
        GoldfishPlayer player = caster.Player;
        int librarySize = player.Library.Length;
        if (life == loss)
        {
            AssertHeld(caster);
            Assert.Equal(librarySize, player.Library.Length);
            return;
        }

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(librarySize + cardsBottomed - draws, player.Library.Length);
        Assert.Equal(life - loss, caster.Life);
        Assert.Null(caster.Loss);
    }
}
