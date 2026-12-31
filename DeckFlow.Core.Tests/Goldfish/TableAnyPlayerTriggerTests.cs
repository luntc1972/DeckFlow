#nullable enable

using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishActivationAndSearchTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises table-wide creature-entry and upkeep triggers and their timing boundaries.</summary>
public sealed class TableAnyPlayerTriggerTests
{
    private const string WardenText = "Whenever another creature enters, you gain 1 life.";
    private const string SaprolingText = "create a 1/1 green Saproling creature token.";
    private static GoldfishCard Warden => ProfileCard("Soul Warden", "Creature — Human Cleric", WardenText, "{W}", 1);
    private static GoldfishCard Creature => ProfileCard("Fixture creature", "Creature", "", "{0}", 0);
    private static GoldfishScript Script => new() { KeepOpeningHand = true, KeepDeckOrder = true };

    /// <summary>Soul Warden rewards a creature spell from each living seat.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cast_CreatureFromAnySeat_GainsOneLife(int position)
    {
        var game = OpenTable([Warden, Creature], [Creature]);
        var controller = game.Seats[0];
        PutIntoPlay(controller.Player, 1);
        double life = controller.Life;

        CastOpeningSpell(game.Seats[position], position == 0 ? 2 : 1);

        Assert.Equal(life + 1, controller.Life);
    }

    /// <summary>Soul Warden rewards each creature in a batch of tokens from any seat.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void CreatureTokenBatchEntered_CreatureTokensFromAnySeat_GainsOneLifePerToken(int position)
    {
        var game = OpenTable([Warden]);
        var controller = game.Seats[0];
        PutIntoPlay(controller.Player, 1);
        double life = controller.Life;
        var maker = game.Seats[position].Player;
        int first = maker.Board.Count;
        GoldfishEffects.CreateToken(maker, 1, inBatch: true);
        GoldfishEffects.CreateToken(maker, 1, inBatch: true);

        maker.CreatureTokenBatchEntered(first, 2);

        Assert.Equal(life + 2, controller.Life);
    }

    /// <summary>Each Warden ignores its own entry and only the Warden already in play sees the rival's entry.</summary>
    [Fact]
    public void Cast_SecondSoulWardenAtRivalSeat_RewardsOnlyFirstWarden()
    {
        var game = OpenTable([Warden], [Warden]);
        var first = game.Seats[0];
        var second = game.Seats[1];
        var before = (first.Life, second.Life);

        CastOpeningSpell(first, 1);
        Assert.Equal(before.Item1, first.Life);
        CastOpeningSpell(second, 1);

        Assert.Equal((before.Item1 + 1, before.Item2), (first.Life, second.Life));
    }

    /// <summary>Carnival of Souls costs its controller life when a rival's creature enters.</summary>
    [Fact]
    public void Cast_RivalCreature_ChargesCarnivalOfSoulsController()
    {
        var carnival = ProfileCard("Carnival of Souls", "Enchantment",
            "Whenever a creature enters, you lose 1 life and add {B}.", "{1}{B}", 2);
        var game = OpenTable([carnival], [Creature]);
        var controller = game.Seats[0];
        PutIntoPlay(controller.Player, 1);
        double life = controller.Life;

        CastOpeningSpell(game.Seats[1], 1);

        Assert.Equal(life - 1, controller.Life);
    }

    /// <summary>Both controller-specific entry wordings limit their reward to the controller's creatures.</summary>
    [Theory]
    [InlineData("another creature you control enters")]
    [InlineData("another creature enters under your control")]
    public void Cast_EntryTriggerRequiresYourCreature_OnlyRewardsControllerEntry(string condition)
    {
        var listener = ProfileCard("Fixture listener", "Creature",
            $"Whenever {condition}, you gain 1 life.", "{0}", 0);
        var game = OpenTable([listener, Creature], [Creature]);
        var controller = game.Seats[0];
        PutIntoPlay(controller.Player, 1);
        double life = controller.Life;

        CastOpeningSpell(game.Seats[1], 1);
        Assert.Equal(life, controller.Life);

        CastOpeningSpell(controller, 2);
        Assert.Equal(life + 1, controller.Life);
    }

    /// <summary>Checks that only Soul Warden rewards rival entry when both listener scopes are present.</summary>
    [Fact]
    public void Cast_WithAnyPlayerAndControllerOnlyEntryListeners_OnlyControllerEntryRewardsBoth()
    {
        var listener = ProfileCard("Fixture listener", "Creature",
            "Whenever another creature you control enters, you gain 1 life.", "{0}", 0);
        var game = OpenTable([Warden, listener, Creature], [Creature]);
        var controller = game.Seats[0];
        PutIntoPlay(controller.Player, 1);
        PutIntoPlay(controller.Player, 2);
        double life = controller.Life;

        CastOpeningSpell(game.Seats[1], 1);
        Assert.Equal(life + 1, controller.Life);

        CastOpeningSpell(controller, 3);
        Assert.Equal(life + 3, controller.Life);
    }

    /// <summary>Noncreature lands, artifacts and enchantments do not reward Soul Warden.</summary>
    [Fact]
    public void Resolve_NoncreaturePermanentsAtEitherSeat_DoesNotRewardSoulWarden()
    {
        GoldfishCard[] permanents = [Land, ProfileCard("Fixture artifact", "Artifact", "", "{0}", 0),
            ProfileCard("Fixture enchantment", "Enchantment", "", "{0}", 0)];
        var game = OpenTable([Warden, .. permanents], permanents);
        var controller = game.Seats[0];
        PutIntoPlay(controller.Player, 1);
        double life = controller.Life;

        foreach (var seat in game.Seats.Take(2))
        {
            int land = seat.Position == 0 ? 2 : 1;
            Assert.True(seat.Player.Hand.Remove(land));
            seat.Player.EnterLand(land);
            CastOpeningSpell(seat, land + 1);
            CastOpeningSpell(seat, land + 2);
        }

        Assert.Equal(life, controller.Life);
    }

    /// <summary>Soul Warden gives no reward after its controller loses or becomes the last player.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateToken_ControllerLostOrHasNoRivals_DoesNotRewardSoulWarden(bool controllerLost)
    {
        var game = OpenTable([Warden]);
        var controller = game.Seats[0];
        PutIntoPlay(controller.Player, 1);
        if (controllerLost)
        {
            controller.Player.Driver.ChangeLife(-controller.Life, checkForLoss: true);
            Assert.NotNull(controller.Loss);
        }
        else
        {
            foreach (var rival in game.Seats.Skip(1))
            {
                rival.Player.Driver.ChangeLife(-rival.Life, checkForLoss: true);
            }

            Assert.Same(controller, game.Winner);
        }

        double life = controller.Life;
        var maker = game.Seats[controllerLost ? 1 : 0].Player;
        GoldfishEffects.CreateToken(maker, 1);

        Assert.Equal(life, controller.Life);
    }

    /// <summary>Checks that the Forces reward every living upkeep and the controller-only effect rewards one upkeep.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_WithEachUpkeepAndYourUpkeepEffects_RewardsOnlyMatchingUpkeeps(bool eliminateSeat)
    {
        var verdant = ProfileCard("Verdant Force", "Creature — Elemental",
            "At the beginning of each upkeep, " + SaprolingText, "{5}{G}{G}{G}", 8);
        var celestial = ProfileCard("Celestial Force", "Creature — Elemental",
            "At the beginning of each upkeep, you gain 3 life.", "{5}{W}{W}{W}", 8);
        var listener = ProfileCard("Fixture upkeep listener", "Enchantment",
            "At the beginning of your upkeep, you gain 1 life.", "{0}", 0);
        var game = CreateTable([verdant, celestial, listener]);
        var controller = game.Seats[0];
        int[] expectedSeats = eliminateSeat ? [1, 3, 0] : [1, 2, 3, 0];
        var observed = new List<(int Seat, int Saprolings, double LifeGained)>();
        double life = controller.Life;

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller.Player, 1);
                PutIntoPlay(controller.Player, 2);
                PutIntoPlay(controller.Player, 3);
                if (eliminateSeat)
                {
                    var eliminated = game.Seats[2];
                    eliminated.Player.Driver.ChangeLife(-eliminated.Life, checkForLoss: true);
                }
            }
            else if (observed.Count < expectedSeats.Length)
            {
                int saprolings = controller.Player.Board.Count(permanent =>
                    permanent.Id == -1 && permanent.Power == 1 && permanent.BaseToughness == 1
                    && permanent.Card.CreatureSubtypes.Contains("Saproling", StringComparer.OrdinalIgnoreCase));
                observed.Add((active.Position, saprolings, controller.Life - life));
                Assert.All(game.Seats.Skip(1), rival => Assert.Empty(rival.Player.Board));
            }
        });

        Assert.Equal(expectedSeats.Select((seat, index) =>
            (seat, index + 1, 3d * (index + 1) + (seat == 0 ? 1 : 0))), observed);
    }

    /// <summary>An ability that specifies your upkeep rewards only its controller's upkeep.</summary>
    [Fact]
    public void Run_YourUpkeep_OnlyRewardsControllersUpkeep()
    {
        var listener = ProfileCard("Fixture upkeep listener", "Enchantment",
            "At the beginning of your upkeep, you gain 3 life.", "{0}", 0);
        var game = CreateTable([listener]);
        var controller = game.Seats[0];
        var lifeGains = new List<double>();
        double life = controller.Life;

        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller.Player, 1);
            }
            else if (game.Turn <= 5)
            {
                lifeGains.Add(controller.Life - life);
            }
        });

        Assert.Equal(new double[] { 0, 0, 0, 3 }, lifeGains);
    }

    /// <summary>Lasting Tarfire rewards its controller's counter placement on either player's turn.</summary>
    [Fact]
    public void PlayOwnTurn_LastingTarfireControllerPutsCountersOnBothTurns_DamagesRivalTwice()
    {
        var tarfire = ProfileCard("Lasting Tarfire", "Enchantment",
            "At the beginning of each end step, if you put a counter on a creature this turn, this enchantment deals 2 damage to each opponent.",
            "{1}{R}", 2);
        var game = CreateTable([tarfire, Creature]);
        var controller = game.Seats[0];
        var rival = game.Seats[1];
        double life = rival.Life;
        var damage = new List<double>();

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                PutIntoPlay(controller.Player, 1);
                PutIntoPlay(controller.Player, 2);
            }

            if (game.Turn <= 2)
            {
                var creature = Assert.Single(controller.Player.Board, permanent => permanent.Creature);
                GoldfishEffects.AddPowerCounters(controller.Player, creature, 1);
                creature.Tapped = true;
                active.Player.PlayOwnTurn();
                damage.Add(life - rival.Life);
            }
        });

        Assert.Equal(new double[] { 2, 4 }, damage);
    }

    /// <summary>One-deck simulations retain the same upkeep reward with or without bracket opponents.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartOwnTurn_OneDeckWithOrWithoutBracket_GainsThreeLife(bool withBracket)
    {
        var celestial = ProfileCard("Celestial Force", "Creature — Elemental",
            "At the beginning of each upkeep, you gain 3 life.", "{5}{W}{W}{W}", 8);
        var game = new GoldfishGame(Deck([Blank], [celestial]), withBracket ? PodProfile.ForBracket(4) : null, 7, 0, null, Script);
        var player = game.Player!;
        player.Open();
        PutIntoPlay(player, 1);
        double life = game.Life;

        player.StartOwnTurn();

        Assert.Equal(life + 3, game.Life);
    }

    /// <summary>Creates a deterministic table and opens every seat's hand for direct actions.</summary>
    internal static TableGame OpenTable(GoldfishCard[] cards, GoldfishCard[]? rivalCards = null)
    {
        var game = CreateTable(cards, rivalCards);
        foreach (var seat in game.Seats)
        {
            seat.Player.Open();
        }

        return game;
    }

    /// <summary>Creates a table with known turn and opening-hand order.</summary>
    private static TableGame CreateTable(GoldfishCard[] cards, GoldfishCard[]? rivalCards = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], cards);
        if (rivalCards is not null)
        {
            for (int position = 1; position < decks.Length; position++)
            {
                decks[position] = Deck([Blank], rivalCards);
            }
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], Script);
    }

    /// <summary>Profiles one fixture card using its Oracle text.</summary>
    private static GoldfishCard ProfileCard(string name, string type, string text, string cost, int manaValue) =>
        Assert.Single(Profile(Card(name, type, text, cost, manaValue)).Library, card => card.Name == name);

    /// <summary>Casts a fixture spell from its owner's opening hand.</summary>
    private static void CastOpeningSpell(TableGame.Seat seat, int id)
    {
        seat.MainPhase = true;
        Assert.Contains(id, seat.Player.Hand);
        Assert.True(seat.Player.Cast(id, free: true));
    }
}
