using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ForecastGapTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks optional draws and removal riders that can eliminate the caster.</summary>
public sealed class OptionalDrawAndRiderTests
{
    private static readonly GoldfishCard Niv = Read("Niv-Mizzet, Ghost Counsel", "Legendary Creature — Spirit Dragon",
        "Flying\nWhenever you gain life, you may pay that much life. If you do, draw that many cards."
        + "\n{T}: Each opponent loses 1 life and you gain 1 life.", "{2}{W}{W}{B}{B}", 6, 5, 5);
    private static readonly GoldfishCard Merchant = Read("Gray Merchant of Asphodel", "Creature — Zombie",
        "When this creature enters, each opponent loses X life, where X is your devotion to black. "
        + "You gain life equal to the life lost this way. (Each {B} in the mana costs of permanents you control counts toward your devotion to black.)",
        "{3}{B}{B}", 5, 2, 4);
    private static readonly GoldfishCard Exsanguinate = Read("Exsanguinate", "Sorcery",
        "Each opponent loses X life. You gain life equal to the life lost this way.", "{X}{B}{B}", 2);
    private static readonly GoldfishCard Kambal = Read("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
        "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.",
        "{1}{W}{B}", 3, 2, 3);
    private static readonly GoldfishCard Rapid = Read("Rapid Hybridization", "Instant",
        "Destroy target creature. It can't be regenerated. That creature's controller creates a 3/3 green Frog Lizard creature token.",
        "{U}", 1);

    /// <summary>Declines Ghost Counsel's payment when the ensuing draws and pending triggers would be lethal.</summary>
    [Theory]
    [InlineData(false, 2, true, true, false, 0, 8)]
    [InlineData(false, 4, true, true, false, 0, 10)]
    [InlineData(true, 3, true, true, false, 0, 9)]
    [InlineData(true, 13, true, true, true, 0, 17)]
    [InlineData(false, 4, false, true, false, 0, 10)]
    [InlineData(false, 4, true, false, false, 6, 4)]
    [InlineData(false, 40, true, true, false, 6, 28)]
    public void CastNext_GhostCounsel_OnlyPaysForSurvivableDraws(bool exsanguinate, int life, bool hasNiv,
        bool hasSheoldred, bool pendingDrain, int expectedDraws, int expectedLife)
    {
        var spell = exsanguinate ? Exsanguinate : Merchant;
        // Both spells model two life lost per opponent. At 13 life, six Sheoldred drains leave
        // one life, which is insufficient for the deferred Kambal trigger.
        RunTableScenario(spell, Enumerable.Repeat(Swamp, 8).ToArray(), hasNiv ? [Niv] : [],
            hasSheoldred ? [Sheoldred] : [], pendingDrain ? [Kambal] : [], (pilot, rival) =>
        {
            var player = pilot.Player;
            pilot.Life = life;
            int pilotLibrary = player.Library.Length;
            int rivalLibrary = rival.Player.Library.Length;
            int casts = player.SpellsCastThisTurn;

            var result = player.Policy.CastNext();

            Assert.True(pilot.Loss is null && pilot.Life > 0, "The pilot must survive the life-gain spell.");
            Assert.Equal(GoldfishCastResult.Progress, result);
            Assert.Equal(casts + 1, player.SpellsCastThisTurn);
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(expectedDraws, player.Hand.Count);
            Assert.Equal(pilotLibrary - expectedDraws, player.Library.Length);
            Assert.Equal((double)expectedLife, pilot.Life);
            Assert.Equal(!exsanguinate, player.Board.Exists(p => p.Card == Merchant));
            Assert.Equal(hasNiv, player.Board.Exists(p => p.Card == Niv));
            Assert.Equal(rivalLibrary, rival.Player.Library.Length);
        });
    }

    /// <summary>Budgets the opposing creature-entry trigger from Rapid Hybridization's replacement token.</summary>
    [Theory]
    [InlineData("Impact Tremors", 1, false, 1)]
    [InlineData("Warleader's Call", 1, false, 1)]
    [InlineData("Impact Tremors", 2, true, 1)]
    [InlineData(null, 1, true, 0)]
    public void TryInstantRemoval_RapidHybridization_BudgetsReplacementToken(string? riderName, int life,
        bool shouldCast, int riderLoss)
    {
        var bears = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
        GoldfishCard[] rivalBoard = riderName switch
        {
            "Impact Tremors" => [bears, Read(riderName, "Enchantment",
                "Whenever a creature you control enters, this enchantment deals 1 damage to each opponent.", "{1}{R}", 2)],
            "Warleader's Call" => [bears, Read(riderName, "Enchantment",
                "Creatures you control get +1/+1.\nWhenever a creature you control enters, this enchantment deals 1 damage to each opponent.",
                "{1}{R}{W}", 3)],
            _ => [bears],
        };

        RunTableScenario(Rapid, [Island, Island], [], rivalBoard, [], (pilot, rival) =>
        {
            var player = pilot.Player;
            pilot.Life = life;
            var creature = Assert.Single(rival.Player.Board, p => p.Card == bears);
            var target = new TableRemoval.Target(rival, creature, Rapid.TableInteraction, pilot);
            int casts = player.SpellsCastThisTurn;
            int rivalLibrary = rival.Player.Library.Length;

            int forecast = GoldfishCastForecast.LifeLoss(player, 1, target, removalMode: true);
            bool cast = TableGame.TryInstantRemoval(pilot, rival, creature);

            if (!shouldCast)
            {
                Assert.True((forecast, cast, pilot.Loss is not null) == (riderLoss, false, false),
                    $"Forecast loss, spell cast, and pilot eliminated: expected ({riderLoss}, False, False), "
                    + $"actual ({forecast}, {cast}, {pilot.Loss is not null}).");
            }

            Assert.Equal(shouldCast, cast);
            Assert.Equal(casts + (shouldCast ? 1 : 0), player.SpellsCastThisTurn);
            Assert.Equal(shouldCast ? Array.Empty<int>() : [1], player.Hand.ToArray());
            Assert.Equal(shouldCast, creature.Removed);
            Assert.Equal(shouldCast ? life - riderLoss : life, pilot.Life);
            Assert.Null(pilot.Loss);
            Assert.Equal(rivalLibrary, rival.Player.Library.Length);
            if (shouldCast)
            {
                var token = Assert.Single(rival.Player.Board, p => p.Creature);
                Assert.True(token.Id < 0);
                Assert.Equal(3, token.StartingPower);
            }
        });
    }

    /// <summary>Sets up the additional rival permanents and full libraries used by these scenarios.</summary>
    private static void RunTableScenario(GoldfishCard spell, GoldfishCard[] lands, GoldfishCard[] ownBoard,
        GoldfishCard[] rivalBoard, GoldfishCard[] otherRivalBoard, Action<TableGame.Seat, TableGame.Seat> verify)
    {
        var decks = Create();
        decks[2] = Deck([Blank], [spell, .. lands, .. ownBoard]);
        decks[0] = Deck([Blank], rivalBoard);
        decks[3] = Deck([Blank], otherRivalBoard);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var pilot = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != pilot || game.Turn != 1)
            {
                return;
            }

            var player = pilot.Player;
            player.Hand.Clear();
            for (int id = 2; id <= lands.Length + ownBoard.Length + 1; id++)
            {
                int index = player.Library.IndexOf(id);
                if (index >= 0)
                {
                    player.SetAside(index);
                }

                if (id <= lands.Length + 1)
                {
                    player.EnterLand(id);
                }
                else
                {
                    player.Resolve(id);
                }
            }

            PutOnBoard(game.Seats[0], rivalBoard.Length);
            PutOnBoard(game.Seats[3], otherRivalBoard.Length);
            player.Hand.Add(1);
            verify(pilot, game.Seats[0]);
            verified = true;
        });
        Assert.True(verified);
    }

    private static void PutOnBoard(TableGame.Seat seat, int count)
    {
        for (int id = 1; id <= count; id++)
        {
            seat.Player.Hand.Remove(id);
            seat.Player.Resolve(id);
        }
    }
}
