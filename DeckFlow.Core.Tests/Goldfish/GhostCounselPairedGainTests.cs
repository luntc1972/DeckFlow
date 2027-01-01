using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ForecastGapTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks that table casts budget life gains, optional draws, and opposing entry triggers.</summary>
public sealed class GhostCounselPairedGainTests
{
    private static readonly GoldfishCard Belladonna = Read("Belladonna Took", "Legendary Creature — Halfling Citizen",
        "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. "
        + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.",
        "{1}{W}", 2, 2, 2);
    private static readonly GoldfishCard Niv = Read("Niv-Mizzet, Ghost Counsel", "Legendary Creature — Spirit Dragon",
        "Flying\nWhenever you gain life, you may pay that much life. If you do, draw that many cards."
        + "\n{T}: Each opponent loses 1 life and you gain 1 life.", "{2}{W}{W}{B}{B}", 6, 5, 5);
    private static readonly GoldfishCard DragonFodder = Read("Dragon Fodder", "Sorcery",
        "Create two 1/1 red Goblin creature tokens.", "{1}{R}", 2);

    /// <summary>Declines Ghost Counsel's draw if paying would make the second token's draw lethal.</summary>
    [Theory]
    [InlineData(2, 1, 1)]
    [InlineData(3, 2, 1)]
    [InlineData(4, 3, 1)]
    [InlineData(5, 1, 2)]
    [InlineData(6, 2, 2)]
    public void CastNext_DragonFodderAgainstSheoldred_OnlyPaysForSurvivableDraws(
        int life, int expectedLife, int expectedDraws)
    {
        AssertDragonFodder(Sheoldred, life, expectedLife, expectedDraws);
    }

    /// <summary>Pays for the optional draw when neither draw incurs a life penalty.</summary>
    [Fact]
    public void CastNext_DragonFodderWithoutSheoldred_PaysForOptionalDraw()
    {
        AssertDragonFodder(null, 4, expectedLife: 4, expectedDraws: 2);
    }

    /// <summary>Declines the optional draw when cast triggers create the paired token entries during a counter.</summary>
    [Fact]
    public void Cast_CounterspellWithPairedTokenEntries_CountersAndSurvives()
    {
        var counterspell = Read("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2);
        var talrand = Read("Talrand, Sky Summoner", "Legendary Creature — Merfolk Wizard",
            "Whenever you cast an instant or sorcery spell, create a 2/2 blue Drake creature token with flying.",
            "{2}{U}{U}", 4, 2, 2);
        // The second cast trigger supplies the token that makes Belladonna draw.
        var pyromancer = Read("Young Pyromancer", "Creature — Human Shaman",
            "Whenever you cast an instant or sorcery spell, create a 1/1 red Elemental creature token.",
            "{1}{R}", 2, 2, 1);

        RunCounterScenario(counterspell, [Island, Island], [talrand, pyromancer, Belladonna, Niv], Sheoldred,
            (pilot, rival) =>
            {
                pilot.Life = 4;

                Assert.False(rival.Player.Cast(0));

                Assert.Equal(1, rival.SpellsCountered);
                Assert.Null(pilot.Loss);
                Assert.Equal(3.0, pilot.Life);
            });
    }

    private static readonly GoldfishCard ImpactTremors = Read("Impact Tremors", "Enchantment",
        "Whenever a creature you control enters, this enchantment deals 1 damage to each opponent.", "{1}{R}", 2);

    /// <summary>Declines Swan Song if the Bird entering for the rival would deal lethal damage.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Cast_SwanSongAgainstImpactTremors_OnlyCountersIfPilotSurvives(int life, bool expectedCounter)
    {
        var swanSong = Read("Swan Song", "Instant",
            "Counter target enchantment, instant, or sorcery spell. Its controller creates a 2/2 blue Bird creature token with flying.",
            "{U}", 1);
        RunCounterScenario(swanSong, [Island], [], ImpactTremors, (pilot, rival) =>
        {
            pilot.Life = life;

            Assert.Equal(!expectedCounter, rival.Player.Cast(0));

            Assert.Equal(expectedCounter ? 1 : 0, rival.SpellsCountered);
            Assert.Equal(expectedCounter, rival.Player.Board.Any(piece => piece.Card.CreatureSubtypes.Contains("Bird")));
            Assert.Null(pilot.Loss);
            Assert.Equal(1.0, pilot.Life);
        });
    }

    /// <summary>Declines Chaos Warp if the shuffled creature can reenter and deal lethal damage.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void TryInstantRemoval_ChaosWarpAgainstImpactTremors_OnlyCastsIfPilotSurvives(int life, bool expectedCast)
    {
        var warp = Read("Chaos Warp", "Instant",
            "The owner of target permanent shuffles it into their library, then reveals the top card of their library. "
            + "If it's a permanent card, they put it onto the battlefield.", "{2}{R}", 3);
        var bears = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
        var decks = Create();
        decks[2] = Deck([Blank], [warp, Mountain, Mountain, Mountain]);
        decks[0] = Deck([Blank], [bears, ImpactTremors, .. Enumerable.Repeat(Forest, 58)]);
        // Keeping deck order lets Warp reveal the Bears it just put on top of the all-land library.
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var pilot = game.Seats[2];
        var rival = game.Seats[0];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != pilot || game.Turn != 1)
            {
                return;
            }

            pilot.Player.Hand.Clear();
            pilot.Player.Hand.Add(1);
            pilot.Player.EnterLand(2);
            pilot.Player.EnterLand(3);
            pilot.Player.EnterLand(4);
            rival.Player.Hand.Remove(1);
            rival.Player.Resolve(1);
            rival.Player.Hand.Remove(2);
            rival.Player.Resolve(2);
            var target = Assert.Single(rival.Player.Board, piece => piece.Card == bears);
            pilot.Life = life;

            Assert.Equal(expectedCast, TableGame.TryInstantRemoval(pilot, rival, target));

            Assert.Equal(expectedCast, target.Removed);
            Assert.Null(pilot.Loss);
            Assert.Equal(1.0, pilot.Life);
            verified = true;
        });
        Assert.True(verified);
    }

    /// <summary>Leaves both spells in hand when the ritual would sacrifice Mox Amber's only color source.</summary>
    [Fact]
    public void CastNext_CullingTheWeakRemovesMoxAmberSource_LeavesBothSpellsInHand()
    {
        var culling = Read("Culling the Weak", "Instant",
            "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.", "{B}", 1);
        var amber = GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card("Mox Amber", "Legendary Artifact",
            "{T}: Add one mana of any color among legendary creatures and planeswalkers you control.", "{0}") with
        {
            ProducedMana = ["W", "U", "B", "R", "G"],
        }).Library[0];
        var payoff = Read("Test Payoff", "Creature — Beast", "", "{2}{W}{B}", 4, 5, 5);

        RunScenario([culling, payoff], [Swamp], [Belladonna, amber], null, (pilot, _) =>
        {
            var player = pilot.Player;
            var victim = Assert.Single(player.Board, piece => piece.Creature);
            Assert.Equal(2, player.Mana.Available);
            int castsBeforePlan = player.SpellsCastThisTurn;

            Assert.NotEqual(GoldfishCastResult.Progress, player.Policy.CastNext());

            Assert.Equal(castsBeforePlan, player.SpellsCastThisTurn);
            Assert.Equal(new[] { 1, 2 }, player.Hand.ToArray());
            Assert.False(victim.Removed);
        });
    }

    private static void AssertDragonFodder(GoldfishCard? rivalCard, int life, int expectedLife, int expectedDraws)
    {
        RunScenario([DragonFodder], [Mountain, Mountain, Mountain], [Belladonna, Niv], rivalCard, (pilot, _) =>
        {
            var player = pilot.Player;
            pilot.Life = life;
            int libraryBeforeCast = player.Library.Length;

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

            Assert.Null(pilot.Loss);
            Assert.Equal((double)expectedLife, pilot.Life);
            Assert.Equal(expectedDraws, player.Hand.Count);
            Assert.Equal(libraryBeforeCast - expectedDraws, player.Library.Length);
        });
    }

    private static void RunCounterScenario(GoldfishCard counter, GoldfishCard[] lands, GoldfishCard[] pilotBoard,
        GoldfishCard rivalPermanent, Action<TableGame.Seat, TableGame.Seat> verify)
    {
        var decks = Create();
        decks[2] = Deck([Spell("Threat", 5) with { Types = CardType.Sorcery }], [rivalPermanent]);
        decks[0] = Deck([Blank], [counter, .. lands, .. pilotBoard]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var rival = game.Seats[2];
        var pilot = game.Seats[0];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != rival || game.Turn != 1)
            {
                return;
            }

            rival.Player.Hand.Remove(1);
            rival.Player.Resolve(1);
            AddCreature(rival, Creature("Previous threat", 7));
            pilot.Player.Hand.Clear();
            pilot.Player.Hand.Add(1);
            for (int id = 2; id <= lands.Length + 1; id++)
            {
                pilot.Player.EnterLand(id);
            }

            for (int id = lands.Length + 2; id <= lands.Length + pilotBoard.Length + 1; id++)
            {
                pilot.Player.Resolve(id);
            }

            verify(pilot, rival);
            verified = true;
        });
        Assert.True(verified);
    }
}
