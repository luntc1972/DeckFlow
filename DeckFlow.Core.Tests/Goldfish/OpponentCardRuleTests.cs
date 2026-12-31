using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishShippedRuleTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises opponent-triggered JSON readings through actual table draws and casts.</summary>
public sealed class OpponentCardRuleTests
{
    private const string Splendor = "Gleaming Splendor";
    private const string Kambal = "Kambal, Consul of Allocation";
    private const string Sheoldred = "Sheoldred, the Apocalypse";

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

    /// <summary>Drains the drawing seat for each card and ends the batch of reactions once that seat loses.</summary>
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

    /// <summary>Profiles a card with a line that only the supplied reading can implement.</summary>
    private static GoldfishCard ReadFixture(string trigger, string kind, int amount = 3)
    {
        const string name = "Fixture Opponent Listener";
        const string line = "Whenever an opponent rings a bell, celebrate.";
        var deck = Profile(Card(name, "Enchantment", line, "{0}", 0));
        var rules = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"effects",
              "effects":[{"kind":"{{kind}}","trigger":"{{trigger}}","amount":{{amount}}}]}]
            """);
        Assert.Empty(rules.Errors);
        var applied = GoldfishReadingApplicator.Apply(deck, rules, table: true);
        Assert.Empty(applied.Warnings);
        Assert.Single(applied.AppliedReadings);
        return Assert.Single(applied.Deck.Library, card => card.Name == name);
    }

    /// <summary>Opens each seat in order so tests can act on the same turn without running the pilot.</summary>
    private static TableGame OpenTable(GoldfishCard[] cards, GoldfishCard[]? rivalCards = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], cards);
        decks[1] = Deck([Blank], rivalCards ?? []);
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

    /// <summary>Profiles a free spell with an otherwise empty text box.</summary>
    private static GoldfishCard Spell(string name, string type) =>
        Assert.Single(Profile(Card(name, type, "", "{0}", 0)).Library, card => card.Name == name);
}
