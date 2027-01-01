using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies symmetric and opponent-only table casting restrictions.</summary>
public sealed class TableCastingRestrictionsTests
{
    private static readonly GoldfishCard FirstInstant = Spell("First instant", 1) with { Types = CardType.Instant };
    private static readonly GoldfishCard SecondInstant = Spell("Second instant", 1) with { Types = CardType.Instant };

    /// <summary>Verifies that each seat gets its own single cast and that a new turn clears the count.</summary>
    [Fact]
    public void Cast_ActiveEidolonRestrictsEachPlayer_ResetsOnNewTurn()
    {
        GoldfishCard eidolon = Read("Eidolon of Rhetoric", "Enchantment Creature — Spirit",
            "Each player can't cast more than one spell each turn.", "{2}{W}", 3);
        TableGame game = CreateGame(eidolon, Blank);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                active.Player.Resolve(1);
                PrepareHand(active.Player, 2, 3);
                Assert.True(active.Player.Cast(2));
                Assert.False(active.Player.Cast(3));
                Assert.Contains(3, active.Player.Hand);

                var opponent = game.Seats[1].Player;
                PrepareHand(opponent, 1, 2);
                Assert.True(opponent.Cast(1));
                Assert.False(opponent.Cast(2));
            }
            else if (game.Turn == 2)
            {
                Assert.True(active.Player.Cast(2));
            }
        });
    }

    /// <summary>Checks that Warp preserves mana when a one-spell rule blocks the cast and resolves when the cast is allowed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Warp_ActiveEidolonRestrictsCasting_OnlyPaysWhenCastIsAllowed(bool alreadyCast)
    {
        var eidolon = Read("Eidolon of Rhetoric", "Enchantment Creature — Spirit",
            "Each player can't cast more than one spell each turn.", "{2}{W}", 3);
        var loadingZone = Read("Loading Zone", "Enchantment",
            "If one or more counters would be put on a creature, Spacecraft, or Planet you control, twice that many of each of those kinds of counters are put on it instead.\nWarp {G}",
            "{3}{G}", 4);
        var forest = ChainedLifeLossTests.BasicLand("Forest", "G");
        var ship = Read("Spacecraft", "Artifact — Spacecraft", "Station\n4+ | Creatures you control get +3/+3.", "{2}", 2);
        var crew = TableTestDecks.Creature("Crew", 2);
        TableGame game = CreateGame(eidolon, Blank, loadingZone, forest, ship, crew);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Resolve(1);
            player.EnterLand(5);
            player.Resolve(6);
            player.Resolve(7);
            if (alreadyCast)
            {
                PrepareHand(player, 2);
                Assert.True(player.Cast(2));
            }

            PrepareHand(player, 4);
            var warped = player.Policy.Warp();
            if (alreadyCast)
            {
                Assert.Null(warped);
                Assert.Contains(4, player.Hand);
                Assert.False(player.Board.Single(permanent => permanent.Id == 5).Tapped);
            }
            else
            {
                Assert.Equal(4, Assert.IsType<GoldfishPlayer.Permanent>(warped).Id);
            }
        });
    }

    /// <summary>Checks that an exempt spell can follow the first restricted cast without allowing a second restricted cast.</summary>
    [Theory]
    [InlineData("Deafening Silence", "Each player can't cast more than one noncreature spell each turn.", CardType.Creature)]
    [InlineData("Ethersworn Canonist", "Each player who has cast a nonartifact spell this turn can't cast additional nonartifact spells.", CardType.Artifact)]
    public void Cast_SelectivelyLimitedSpell_DoesNotBlockAnExemptSpell(string name, string rule, CardType exempt)
    {
        GoldfishCard restriction = Read(name, "Enchantment", rule, "{W}", 1);
        GoldfishCard exemptSpell = Spell("Exempt", 1) with
        {
            IsPermanent = true,
            Types = exempt,
            IsCreature = exempt == CardType.Creature,
        };
        TableGame game = CreateGame(restriction, Blank, exemptSpell);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            active.Player.Resolve(1);
            PrepareHand(active.Player, 2, 3, 4);
            Assert.True(active.Player.Cast(2));
            Assert.True(active.Player.Cast(4));
            Assert.False(active.Player.Cast(3));
        });
    }

    /// <summary>Checks both command zones and confirms that the opponent can still cast from hand.</summary>
    [Fact]
    public void Cast_OpponentsOfDrannithAreLimitedToHand()
    {
        GoldfishCard drannith = Read("Drannith Magistrate", "Creature — Human Wizard",
            "Your opponents can't cast spells from anywhere other than their hands.", "{1}{W}", 2);
        var commander = TableTestDecks.Creature("Other commander", 2);
        TableGame game = CreateGame(drannith, commander);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            active.Player.Resolve(1);
            var opponent = game.Seats[1].Player;
            PrepareHand(opponent, 1);
            Assert.False(opponent.CostToPay(0, out _).IsPayable);
            Assert.False(opponent.Cast(0));
            Assert.True(opponent.Cast(1));
            Assert.True(active.Player.CostToPay(0, out _).IsPayable);
        });
    }

    /// <summary>Checks that only the active controller can cast while Voice of Victory is in play.</summary>
    [Fact]
    public void Cast_OpponentsOfVoiceCannotCastDuringItsControllerTurn()
    {
        GoldfishCard voice = Read("Voice of Victory", "Creature — Human Bard",
            "Your opponents can't cast spells during your turn.", "{1}{W}", 2);
        TableGame game = CreateGame(voice, Blank);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                active.Player.Resolve(1);
                PrepareHand(active.Player, 2);
                Assert.True(active.Player.Cast(2));

                var opponent = game.Seats[1].Player;
                PrepareHand(opponent, 1);
                Assert.False(opponent.Cast(1));
            }
            else if (game.Turn == 2)
            {
                Assert.True(active.Player.Cast(1));
            }
        });
    }

    /// <summary>Builds a fixed table with the restriction in seat zero and a rival commander in seat one.</summary>
    private static TableGame CreateGame(GoldfishCard restriction, GoldfishCard commander, GoldfishCard? exempt = null,
        params GoldfishCard[] additionalCards)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([TableTestDecks.Creature("Own commander", 2)],
            [restriction, FirstInstant, SecondInstant, exempt ?? Blank, .. additionalCards]);
        decks[1] = Deck([commander], [FirstInstant, SecondInstant]);
        return new TableGame(decks, 11, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }

    /// <summary>Replaces the opening hand with the specified physical card IDs.</summary>
    private static void PrepareHand(GoldfishPlayer player, params int[] cards)
    {
        player.Hand.Clear();
        player.Hand.AddRange(cards);
    }

    /// <summary>Profiles the printed restriction through the same reader used by the table.</summary>
    private static GoldfishCard Read(string name, string type, string oracle, string cost, int value) =>
        GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(name, type, oracle, cost, value))
            .Library.Single(card => card.Name == name);
}
