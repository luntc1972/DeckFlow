using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishShippedRuleTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises opponent-triggered JSON readings through actual table draws and casts.</summary>
public sealed class OpponentCardRuleTests
{
    private const string Splendor = "Gleaming Splendor";
    private const string Kambal = "Kambal, Consul of Allocation";
    private const string Sheoldred = "Sheoldred, the Apocalypse";
    private const string FixtureLine = "Whenever an opponent rings a bell, celebrate.";

    /// <summary>Shows that each trigger runs a generic effect on a card defined only through JSON.</summary>
    [Theory]
    [InlineData("opponentDraws", 9)]
    [InlineData("opponentSecondDraw", 3)]
    [InlineData("opponentNoncreatureCast", 3)]
    public void JsonOnlyOpponentRuleRunsAtATable(string trigger, int gain)
    {
        GoldfishCard card = ReadFixture(trigger, "lifeGain");
        var game = OpenTable([card], [Spell("Rival artifact", "Artifact")]);
        var controller = game.Seats[0];
        var rival = game.Seats[1];

        Place(controller, 1);
        rival.Player.Draw(3);
        Assert.True(rival.Player.Cast(1, free: true));

        Assert.Equal(40 + gain, controller.Life);
        Assert.True(Deck([Blank], [card]).Facts.HasCounselModels);
    }

    /// <summary>Drains the drawing seat for each card while that seat can still lose life.</summary>
    [Theory]
    [InlineData(30, 24, false)]
    [InlineData(3, -1, true)]
    public void SheoldredTargetsEachDrawUntilTheDrawerLoses(int startingLife, int endingLife, bool eliminated)
    {
        var game = OpenTable([ShippedCard(Sheoldred)]);
        var controller = game.Seats[0];
        var drawer = game.Seats[1];
        drawer.Life = startingLife;
        game.Seats[2].Life = 1;
        game.Seats[3].Life = 70;
        Place(controller, 1);

        drawer.Player.Draw(3);

        Assert.Equal(endingLife, drawer.Life);
        Assert.Equal(eliminated, drawer.Loss is not null);
        Assert.Equal(1, game.Seats[2].Life);
        Assert.Equal(70, game.Seats[3].Life);
        Assert.Equal(40, controller.Life);
    }

    /// <summary>Counts individual draws across events and remembers which opponent crossed the threshold.</summary>
    [Fact]
    public void SplendorTriggersOnEachRivalsSecondDraw()
    {
        var game = OpenTable([ShippedCard(Splendor)]);
        var controller = game.Seats[0];
        var firstRival = game.Seats[1].Player;
        var secondRival = game.Seats[2].Player;
        Place(controller, 1);

        firstRival.Draw(1);
        Assert.Equal(0, controller.Player.TokenCount(GoldfishTokenType.Treasure));
        firstRival.Draw(1);
        Assert.Equal(1, controller.Player.TokenCount(GoldfishTokenType.Treasure));
        firstRival.Draw(1);
        Assert.Equal(1, controller.Player.TokenCount(GoldfishTokenType.Treasure));
        secondRival.Draw(3);
        Assert.Equal(2, controller.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    /// <summary>Preserves the second-draw Treasure before any lethal per-card drain in a draw batch.</summary>
    [Fact]
    public void SplendorResolvesBeforeSheoldredDuringABatch()
    {
        var game = OpenTable([ShippedCard(Sheoldred), ShippedCard(Splendor)]);
        var controller = game.Seats[0];
        var rival = game.Seats[1];
        Place(controller, 1);
        Place(controller, 2);
        rival.Life = 2;

        rival.Player.Draw(3);

        Assert.NotNull(rival.Loss);
        Assert.Equal(1, controller.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    /// <summary>Ignores creature casts and gives the controller life even when the offending spell's caster loses.</summary>
    [Fact]
    public void KambalDrainsOnlyTheNoncreatureCaster()
    {
        var game = OpenTable([ShippedCard(Kambal)], [Spell("Rival creature", "Creature"), Spell("Rival artifact", "Artifact")]);
        var controller = game.Seats[0];
        var caster = game.Seats[1];
        var lowerLife = game.Seats[2];
        caster.Life = 2;
        lowerLife.Life = 1;
        game.Seats[3].Life = 70;
        Place(controller, 1);

        Assert.True(caster.Player.Cast(1, free: true));
        Assert.Equal(2, caster.Life);
        Assert.Equal(40, controller.Life);

        caster.Player.Cast(2, free: true);
        Assert.Equal(0, caster.Life);
        Assert.NotNull(caster.Loss);
        Assert.Equal(42, controller.Life);
        Assert.Equal(1, lowerLife.Life);
        Assert.Equal(70, game.Seats[3].Life);
    }

    /// <summary>Keeps Kambal after Rhystic Study's draw and before Esper Sentinel's draw.</summary>
    [Fact]
    public void KambalKeepsItsPlaceBetweenTheCastReactions()
    {
        var sentinel = Profile(Card("Esper Sentinel", "Artifact Creature", "", "{0}", 0) with
        {
            Power = "1",
            Toughness = "1",
        }).Library.Single(card => card.Name == "Esper Sentinel");
        var game = OpenTable(
            [ShippedCard(Kambal), Spell("Rhystic Study", "Enchantment"), sentinel],
            [ShippedCard(Sheoldred), Spell("Rival artifact", "Artifact")]);
        var controller = game.Seats[0];
        var caster = game.Seats[1];
        Place(controller, 1);
        Place(controller, 2);
        Place(controller, 3);
        Place(caster, 1);
        caster.Life = 2;
        int hand = controller.Player.Hand.Count;

        caster.Player.Cast(2, free: true);

        Assert.NotNull(caster.Loss);
        Assert.Equal(40, controller.Life);
        Assert.Equal(hand + 2, controller.Player.Hand.Count);
    }

    /// <summary>Ignores a draw batch from a seat that was already eliminated by an earlier drain.</summary>
    [Fact]
    public void EliminatedOpponentCannotTriggerDrawRules()
    {
        var game = OpenTable([ShippedCard(Splendor), ShippedCard(Sheoldred)]);
        var controller = game.Seats[0];
        var rival = game.Seats[1];
        Place(controller, 1);
        Place(controller, 2);
        rival.Life = 2;
        rival.Player.Draw(1);
        Assert.NotNull(rival.Loss);

        rival.Player.Draw(2);

        Assert.Equal(0, rival.Life);
        Assert.Equal(0, controller.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    /// <summary>Cuts reciprocal draw effects when a listener is already on the current trigger path.</summary>
    [Fact]
    public void ReciprocalJsonDrawRulesStopWithoutDeckingEitherPlayer()
    {
        GoldfishCard listener = ReadFixture("opponentDraws", "draw", 1);
        var game = OpenTable([listener], [listener]);
        var first = game.Seats[0];
        var second = game.Seats[1];
        Place(first, 1);
        Place(second, 1);
        int firstHand = first.Player.Hand.Count;
        int secondHand = second.Player.Hand.Count;

        first.Player.Draw(1);

        Assert.Equal(firstHand + 2, first.Player.Hand.Count);
        Assert.Equal(secondHand + 1, second.Player.Hand.Count);
        Assert.Null(first.Loss);
        Assert.Null(second.Loss);
    }

    /// <summary>Allows Niv-Mizzet and Sheoldred to repeat own draws until the library cannot supply two cards.</summary>
    [Fact]
    public void SheoldredAndGhostCounselStillRepeatTheOwnDrawLine()
    {
        var niv = Profile(Card("Niv-Mizzet, Ghost Counsel", "Legendary Creature — Spirit Dragon",
            "Whenever you gain life, you may pay that much life. If you do, draw that many cards.",
            "{2}{W}{W}{B}{B}", 6)).Library.Single(card => card.Name == "Niv-Mizzet, Ghost Counsel");
        var game = OpenTable([ShippedCard(Sheoldred), niv]);
        var controller = game.Seats[0];
        Place(controller, 1);
        Place(controller, 2);
        int remaining = controller.Player.Library.Length;
        Assert.True(remaining > 2);

        controller.Player.Draw(1);

        Assert.InRange(controller.Player.Library.Length, 0, 1);
        Assert.Null(controller.Loss);
    }

    /// <summary>Confirms the table pilot wants to cast each migrated permanent when it has enough mana.</summary>
    [Theory]
    [InlineData(Splendor)]
    [InlineData(Kambal)]
    [InlineData(Sheoldred)]
    public void PilotCastsShippedOpponentRule(string name)
    {
        var game = OpenTable([ShippedCard(name)]);
        var player = game.Seats[0].Player;
        player.Mana.Float(new Mana(ManaColor.White, 2));
        player.Mana.Float(new Mana(ManaColor.Black, 4));

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Contains(player.Board, permanent => permanent.Card.Name == name);
    }

    /// <summary>Resolves both controllers' cast reactions even when the first eliminates the caster.</summary>
    [Fact]
    public void Cast_TwoKambalControllers_BothGainLifeAfterCasterLoses()
    {
        var kambal = ShippedCard(Kambal);
        var game = OpenTable([kambal], [Spell("Rival artifact", "Artifact")], [kambal]);
        var first = game.Seats[0];
        var caster = game.Seats[1];
        var second = game.Seats[2];
        PlaceShippedRule(first, Kambal, Trigger.OpponentNoncreatureCast);
        PlaceShippedRule(second, Kambal, Trigger.OpponentNoncreatureCast);
        caster.Life = 2;
        Assert.Contains(1, caster.Player.Hand);

        caster.Player.Cast(1, free: true);

        Assert.Equal(1, caster.Player.NoncreatureSpellsCastThisTurn);
        Assert.Equal(0, caster.Life);
        Assert.NotNull(caster.Loss);
        Assert.Equal(42, first.Life);
        Assert.Equal(42, second.Life);
    }

    /// <summary>Stops later cast reactions when Kambal eliminates the last opponent.</summary>
    [Fact]
    public void Cast_KambalEliminatesLastOpponent_SkipsLaterReaction()
    {
        var listener = ReadFixture("opponentNoncreatureCast", "draw", 1);
        var game = OpenTable([ShippedCard(Kambal), listener], [Spell("Rival artifact", "Artifact")]);
        var controller = game.Seats[0];
        var caster = game.Seats[1];
        PlaceShippedRule(controller, Kambal, Trigger.OpponentNoncreatureCast);
        Place(controller, 2);
        controller.Player.Draw(controller.Player.Library.Length, opening: true);
        game.Seats[2].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        game.Seats[3].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        caster.Life = 2;

        caster.Player.Cast(1, free: true);

        Assert.Equal(TableLossCause.Drain, caster.Loss?.Cause);
        Assert.Null(controller.Loss);
        Assert.Same(controller, game.Winner);
    }

    /// <summary>Resolves both cast reactions when Kambal eliminates the caster and other opponents remain.</summary>
    [Fact]
    public void Cast_KambalEliminatesCasterWithOpponentsRemaining_ResolvesLaterReaction()
    {
        var listener = ReadFixture("opponentNoncreatureCast", "lifeGain");
        var game = OpenTable([ShippedCard(Kambal), listener], [Spell("Rival artifact", "Artifact")]);
        var controller = game.Seats[0];
        var caster = game.Seats[1];
        PlaceShippedRule(controller, Kambal, Trigger.OpponentNoncreatureCast);
        Place(controller, 2);
        caster.Life = 2;
        Assert.All(game.Seats, seat => Assert.Null(seat.Loss));

        caster.Player.Cast(1, free: true);

        Assert.Equal(TableLossCause.Drain, caster.Loss?.Cause);
        Assert.Equal(0, caster.Life);
        Assert.Equal(45, controller.Life);
        Assert.Null(controller.Loss);
    }

    /// <summary>Creates a Treasure when a rival draws its second card before losing to an empty library.</summary>
    [Fact]
    public void Draw_EmptyLibraryAfterSecondDraw_SplendorCreatesTreasure()
    {
        var game = OpenTable([ShippedCard(Splendor)]);
        var controller = game.Seats[0];
        var drawer = game.Seats[1];
        drawer.Player.Draw(drawer.Player.Library.Length - 2, opening: true);
        PlaceShippedRule(controller, Splendor, Trigger.OpponentSecondDraw);
        Assert.Equal(2, drawer.Player.Library.Length);

        drawer.Player.Draw(3);

        Assert.Equal(TableLossCause.EmptyLibrary, drawer.Loss?.Cause);
        Assert.Equal(1, controller.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    /// <summary>Resolves the later second-draw reaction after the first controller eliminates the drawer.</summary>
    [Fact]
    public void Draw_SheoldredEliminatesDrawer_LaterSplendorCreatesTreasure()
    {
        var game = OpenTable([ShippedCard(Sheoldred)], thirdSeatCards: [ShippedCard(Splendor)]);
        var drawer = game.Seats[1];
        var splendor = game.Seats[2];
        PlaceShippedRule(game.Seats[0], Sheoldred, Trigger.OpponentDraws);
        PlaceShippedRule(splendor, Splendor, Trigger.OpponentSecondDraw);
        drawer.Life = 2;
        Assert.Equal(0, splendor.Player.TokenCount(GoldfishTokenType.Treasure));

        drawer.Player.Draw(2);

        Assert.Equal(0, drawer.Life);
        Assert.NotNull(drawer.Loss);
        Assert.Equal(1, splendor.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    /// <summary>Resolves a later controller's reaction for every card drawn before Sheoldred eliminates the drawer.</summary>
    [Theory]
    [InlineData(1, 43)]
    [InlineData(3, 49)]
    public void Draw_SheoldredEliminatesDrawer_LaterControllerGainsLifePerCard(int count, int expectedLife)
    {
        var listener = ReadFixture("opponentDraws", "lifeGain");
        var game = OpenTable([ShippedCard(Sheoldred)], thirdSeatCards: [listener]);
        var drawer = game.Seats[1];
        var later = game.Seats[2];
        PlaceShippedRule(game.Seats[0], Sheoldred, Trigger.OpponentDraws);
        Place(later, 1);
        drawer.Life = 2;

        drawer.Player.Draw(count);

        Assert.Equal(0, drawer.Life);
        Assert.Equal(TableLossCause.Drain, drawer.Loss?.Cause);
        Assert.Equal(expectedLife, later.Life);
    }

    /// <summary>Notifies opponents of both draws when the drawer loses during the nested draw or its outer dispatch.</summary>
    [Theory]
    [InlineData(false, TableLossCause.Drain)]
    [InlineData(true, TableLossCause.EmptyLibrary)]
    public void Draw_DrawerLosesAfterQueuingNestedDraw_OpponentReactsToBothCards(bool emptyLibrary, TableLossCause cause)
    {
        var jace = Blank with { Name = "Jace, Arcane Strategist", IsPermanent = true, StartingLoyalty = 4 };
        var counterListener = Spell("Fixture counter listener", "Creature") with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.SelfCountersAdded, emptyLibrary ? 2 : 1)],
        };
        var lifeListener = ReadFixture("opponentDraws", "lifeGain");
        var game = OpenTable([ShippedCard(Sheoldred)], [jace, counterListener], [lifeListener]);
        var drawer = game.Seats[1];
        var later = game.Seats[2];
        Place(drawer, 1);
        Place(drawer, 2);
        drawer.Player.Draw(1);
        if (emptyLibrary)
        {
            drawer.Player.Draw(drawer.Player.Library.Length - 2, opening: true);
        }
        PlaceShippedRule(game.Seats[0], Sheoldred, Trigger.OpponentDraws);
        Place(later, 1);
        drawer.Life = 2;
        int hand = drawer.Player.Hand.Count;
        Assert.All(game.Seats, seat => Assert.Null(seat.Loss));

        drawer.Player.Draw(1);

        Assert.Equal(cause, drawer.Loss?.Cause);
        Assert.Equal(hand + 2, drawer.Player.Hand.Count);
        Assert.Equal(46, later.Life);
    }

    /// <summary>Resolves one reaction per card drawn before the library runs out.</summary>
    [Fact]
    public void Draw_EmptyLibraryAfterTwoCards_ControllerGainsLifeTwice()
    {
        var listener = ReadFixture("opponentDraws", "lifeGain");
        var game = OpenTable([listener]);
        var controller = game.Seats[0];
        var drawer = game.Seats[1];
        drawer.Player.Draw(drawer.Player.Library.Length - 2, opening: true);
        Place(controller, 1);
        Assert.All(game.Seats, seat => Assert.Null(seat.Loss));

        drawer.Player.Draw(3);

        Assert.Equal(TableLossCause.EmptyLibrary, drawer.Loss?.Cause);
        Assert.Equal(46, controller.Life);
    }

    /// <summary>Stops later per-card reactions when Sheoldred eliminates the last opponent.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Draw_FirstCardEliminatesLastOpponent_SkipsLaterPerCardReactions(int count)
    {
        var listener = ReadFixture("opponentDraws", "draw", 1);
        var game = OpenTable([ShippedCard(Sheoldred), listener]);
        var controller = game.Seats[0];
        var drawer = game.Seats[1];
        PlaceShippedRule(controller, Sheoldred, Trigger.OpponentDraws);
        Place(controller, 2);
        controller.Player.Draw(controller.Player.Library.Length, opening: true);
        game.Seats[2].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        game.Seats[3].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        drawer.Life = 2;

        drawer.Player.Draw(count);

        Assert.Equal(TableLossCause.Drain, drawer.Loss?.Cause);
        Assert.Null(controller.Loss);
        Assert.Same(controller, game.Winner);
    }

    /// <summary>Skips a second-draw reaction when the drawer runs out of cards and leaves a winner.</summary>
    [Fact]
    public void Draw_LastOpponentRunsOutAfterSecondCard_SkipsSecondDrawReaction()
    {
        var listener = ReadFixture("opponentSecondDraw", "draw", 1);
        var game = OpenTable([listener]);
        var controller = game.Seats[0];
        var drawer = game.Seats[1];
        Place(controller, 1);
        controller.Player.Draw(controller.Player.Library.Length, opening: true);
        drawer.Player.Draw(drawer.Player.Library.Length - 2, opening: true);
        game.Seats[2].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        game.Seats[3].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);

        drawer.Player.Draw(3);

        Assert.Equal(TableLossCause.EmptyLibrary, drawer.Loss?.Cause);
        Assert.Null(controller.Loss);
        Assert.Same(controller, game.Winner);
    }

    /// <summary>Skips a cast reaction when the caster takes lethal damage from their own Lotho.</summary>
    [Fact]
    public void Cast_LastOpponentDiesToLotho_SkipsNoncreatureCastReaction()
    {
        var listener = ReadFixture("opponentNoncreatureCast", "draw", 1);
        var lotho = Spell("Lotho, Corrupt Shirriff", "Legendary Creature — Halfling Rogue");
        var game = OpenTable([listener], [lotho, Spell("First artifact", "Artifact"), Spell("Second artifact", "Artifact")]);
        var controller = game.Seats[0];
        var caster = game.Seats[1];
        Place(caster, 1);
        Assert.True(caster.Player.Cast(2, free: true));
        Place(controller, 1);
        controller.Player.Draw(controller.Player.Library.Length, opening: true);
        game.Seats[2].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        game.Seats[3].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        caster.Life = 1;

        caster.Player.Cast(3, free: true);

        Assert.Equal(2, caster.Player.NoncreatureSpellsCastThisTurn);
        Assert.Equal(TableLossCause.SelfDamage, caster.Loss?.Cause);
        Assert.Null(controller.Loss);
        Assert.Same(controller, game.Winner);
    }

    /// <summary>Skips both kinds of opponent draw reactions when the drawer has already lost.</summary>
    [Theory]
    [InlineData(TableLossCause.Combat)]
    [InlineData(TableLossCause.CommanderDamage)]
    [InlineData(TableLossCause.OwnLifePayment)]
    [InlineData(TableLossCause.EmptyLibrary)]
    public void Draw_AlreadyEliminatedDrawer_SkipsDrawReactions(TableLossCause cause)
    {
        var perCard = ReadFixture("opponentDraws", "lifeGain");
        var secondDraw = ReadFixture("opponentSecondDraw", "lifeGain");
        var game = OpenTable([perCard], thirdSeatCards: [secondDraw]);
        var drawer = game.Seats[1];
        Place(game.Seats[0], 1);
        Place(game.Seats[2], 1);
        drawer.Loss = new TableLoss(cause, null, 1);
        int hand = drawer.Player.Hand.Count;

        drawer.Player.Draw(2);

        Assert.Equal(hand + 2, drawer.Player.Hand.Count);
        Assert.All(game.Seats, seat => Assert.Equal(40, seat.Life));
    }

    /// <summary>Suppresses a printed land's life-gain reaction when it is on the battlefield as a land.</summary>
    [Fact]
    public void GainLife_PrintedLandWithLifeGainRule_OpponentsKeepTheirLife()
    {
        var land = Spell("Fixture draining land", "Land") with
        {
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.LifeGained, 1)],
        };
        var game = OpenTable([land]);
        var controller = game.Seats[0];
        Assert.True(controller.Player.Hand.Remove(1));
        controller.Player.EnterLand(1);
        var permanent = Assert.Single(controller.Player.Board);
        Assert.True(permanent.Land);
        Assert.True(permanent.Card.IsLand);

        controller.Player.GainLife(1);

        Assert.Equal(41, controller.Life);
        Assert.All(game.Seats.Skip(1), seat => Assert.Equal(40, seat.Life));
    }

    /// <summary>Uses the battlefield face to determine whether each opponent rule is active.</summary>
    [Theory]
    [InlineData("opponentDraws", true, false, 40)]
    [InlineData("opponentDraws", false, false, 43)]
    [InlineData("opponentDraws", true, true, 43)]
    [InlineData("opponentSecondDraw", true, false, 40)]
    [InlineData("opponentSecondDraw", false, false, 43)]
    [InlineData("opponentSecondDraw", true, true, 43)]
    [InlineData("opponentNoncreatureCast", true, false, 40)]
    [InlineData("opponentNoncreatureCast", false, false, 43)]
    [InlineData("opponentNoncreatureCast", true, true, 43)]
    public void OpponentRule_ModalOrPrintedLand_UsesBattlefieldFace(string trigger, bool playAsLand, bool printedLand, int expectedLife)
    {
        var fixture = printedLand
            ? Card("Fixture Bell Tower", "Land", $"{FixtureLine}\n{{T}}: Add {{G}}.") with
            {
                ProducedMana = ["G"],
            }
            : ModalListener();
        var card = ReadFixture(trigger, "lifeGain", fixture: fixture);
        var game = OpenTable([card], [Spell("Rival artifact", "Artifact")]);
        var controller = game.Seats[0];
        var rival = game.Seats[1].Player;

        if (playAsLand)
        {
            Assert.True(controller.Player.Hand.Remove(1));
            controller.Player.EnterLand(1);
        }
        else
        {
            Place(controller, 1);
        }

        var permanent = Assert.Single(controller.Player.Board);
        Assert.Equal(card.Name, permanent.Card.Name);
        Assert.Equal(playAsLand, permanent.Land);
        Assert.Equal(printedLand, permanent.Card.IsLand);
        Assert.True(permanent.Card.HasLandFace);
        Assert.Equal(new Mana(ManaColor.Green, 1), permanent.Card.LandMana);
        var effect = Assert.Single(permanent.Card.Effects);
        Assert.Equal(Enum.Parse<Trigger>(trigger, ignoreCase: true), effect.Trigger);
        Assert.Equal(EffectKind.LifeGain, effect.Kind);
        Assert.Equal(3, effect.Amount);
        Assert.Equal(40, controller.Life);

        if (effect.Trigger == Trigger.OpponentNoncreatureCast)
        {
            Assert.True(rival.Cast(1, free: true));
        }
        else
        {
            rival.Draw(effect.Trigger == Trigger.OpponentSecondDraw ? 2 : 1);
        }

        Assert.Equal(expectedLife, controller.Life);
    }

    /// <summary>Resolves life-gain follow-ups during a plain draw before another opponent can react.</summary>
    [Fact]
    public void Draw_OpponentReactionQueuesDrain_DrainResolvesBeforeNextController()
    {
        var listener = ReadFixture("opponentDraws", "lifeGain");
        const string name = "Life gain listener";
        var drain = Assert.Single(Profile(Card(name, "Enchantment", "Whenever you gain life, each opponent loses 1 life.", "{0}", 0))
            .Library, card => card.Name == name);
        Assert.Contains(drain.Effects, effect => effect.Trigger == Trigger.LifeGained && effect.Kind == EffectKind.OpponentLifeLoss);
        var game = OpenTable([listener, drain], thirdSeatCards: [listener]);
        var first = game.Seats[0];
        var drawer = game.Seats[1];
        var second = game.Seats[2];
        Place(first, 1);
        Place(first, 2);
        Place(second, 1);
        second.Life = 1;

        drawer.Player.Draw(1);

        Assert.Equal(43, first.Life);
        Assert.Equal(39, drawer.Life);
        Assert.Equal(0, second.Life);
        Assert.NotNull(second.Loss);
    }

    /// <summary>Floors the threat of a draw-only opponent listener even without a simulation note.</summary>
    [Theory]
    [InlineData("opponentDraws")]
    [InlineData("opponentSecondDraw")]
    [InlineData("opponentNoncreatureCast")]
    public void Threat_DrawOnlyOpponentRule_ScoresOne(string trigger)
    {
        var card = ReadFixture(trigger, "draw", 1);
        Assert.False(card.IsCreature);
        Assert.Null(card.SimulationNote);
        var effect = Assert.Single(card.Effects);
        Assert.Equal(Enum.Parse<Trigger>(trigger, ignoreCase: true), effect.Trigger);
        Assert.Equal(EffectKind.Draw, effect.Kind);

        Assert.Equal(1, GoldfishPolicy.Threat(card));
    }

    /// <summary>Keeps the drawer's pending gain behind both opponents' draw reactions.</summary>
    [Fact]
    public void Draw_OpponentDrainWithoutGain_LeavesOwnDrawEffectPending()
    {
        var listener = ReadFixture("opponentDraws", "drain", 1);
        var drain = Assert.Single(listener.Effects);
        Assert.Equal(EffectKind.TargetOpponentLifeLoss, drain.Kind);
        Assert.Equal(0, drain.DrainLifeGain);
        Assert.False(drain.GainLifeLost);
        const string name = "Draw life listener";
        var gain = Assert.Single(Profile(Card(name, "Enchantment", "Whenever you draw a card, you gain 1 life.", "{0}", 0))
            .Library, card => card.Name == name);
        Assert.Contains(gain.Effects, effect => effect.Trigger == Trigger.CardDrawn && effect.Kind == EffectKind.LifeGain);
        var game = OpenTable([listener], [gain], [ShippedCard(Sheoldred)]);
        var first = game.Seats[0];
        var drawer = game.Seats[1];
        Place(first, 1);
        Place(drawer, 1);
        PlaceShippedRule(game.Seats[2], Sheoldred, Trigger.OpponentDraws);
        drawer.Life = 3;

        drawer.Player.Draw(1);

        Assert.Equal(40, first.Life);
        Assert.Equal(0, drawer.Life);
        Assert.NotNull(drawer.Loss);
    }

    /// <summary>Defines a front-face listener backed by a green-producing land.</summary>
    private static ScryfallCardData ModalListener() =>
        Card("Fixture Bell // Fixture Grove", "Enchantment // Land", "", "{0}", 0) with
        {
            Layout = "modal_dfc",
            ProducedMana = ["G"],
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Fixture Bell",
                    TypeLine = "Enchantment",
                    ManaCost = "{0}",
                    OracleText = FixtureLine,
                },
                new ScryfallFaceData
                {
                    Name = "Fixture Grove",
                    TypeLine = "Land",
                    OracleText = "{T}: Add {G}.",
                },
            ],
        };

    /// <summary>Profiles a card with a line that only the supplied reading can implement.</summary>
    private static GoldfishCard ReadFixture(string trigger, string kind, int amount = 3, ScryfallCardData? fixture = null)
    {
        fixture ??= Card("Fixture Opponent Listener", "Enchantment", FixtureLine, "{0}", 0);
        var deck = Profile(fixture);
        string targets = kind == "drain" ? ",\"opponents\":\"one\"" : "";
        var rules = GoldfishReadingReader.Read($$"""
            [{"card":"{{fixture.Name}}","line":"{{FixtureLine}}","outcome":"effects",
              "effects":[{"kind":"{{kind}}","trigger":"{{trigger}}","amount":{{amount}}{{targets}}}]}]
            """);
        Assert.Empty(rules.Errors);
        var applied = GoldfishReadingApplicator.Apply(deck, rules, table: true);
        Assert.Empty(applied.Warnings);
        Assert.Single(applied.AppliedReadings);
        return Assert.Single(applied.Deck.Library, card => card.Name == fixture.Name);
    }

    /// <summary>Opens each seat in order so tests can act on the same turn without running the pilot.</summary>
    private static TableGame OpenTable(GoldfishCard[] cards, GoldfishCard[]? rivalCards = null, GoldfishCard[]? thirdSeatCards = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], cards);
        decks[1] = Deck([Blank], rivalCards ?? []);
        if (thirdSeatCards is not null)
        {
            decks[2] = Deck([Blank], thirdSeatCards);
        }

        var game = new TableGame(decks, 7, 0, script: new GoldfishScript
        {
            KeepOpeningHand = true,
            KeepDeckOrder = true,
        });
        foreach (var seat in game.Seats)
        {
            seat.Player.Open();
        }

        return game;
    }

    /// <summary>Places an opening card on the battlefield without generating a cast event.</summary>
    private static void Place(TableGame.Seat seat, int id)
    {
        Assert.True(seat.Player.Hand.Remove(id));
        seat.Player.Resolve(id);
    }

    /// <summary>Places a shipped listener and verifies that its opponent rule is on the battlefield.</summary>
    private static void PlaceShippedRule(TableGame.Seat seat, string name, Trigger trigger)
    {
        Place(seat, 1);
        var permanent = Assert.Single(seat.Player.Board);
        Assert.Equal(name, permanent.Card.Name);
        Assert.False(permanent.Land);
        Assert.False(permanent.Card.IsLand);
        Assert.Contains(permanent.Card.Lines, line => line.FromCardRule);
        Assert.Contains(permanent.Card.Effects, effect => effect.Trigger == trigger);
    }

    /// <summary>Profiles a free spell with an otherwise empty text box.</summary>
    private static GoldfishCard Spell(string name, string type) =>
        Assert.Single(Profile(Card(name, type, "", "{0}", 0)).Library, card => card.Name == name);
}
