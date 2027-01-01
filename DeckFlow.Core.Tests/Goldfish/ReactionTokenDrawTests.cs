using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks whether cast policy accounts for draws caused by token entry reactions.</summary>
public sealed class ReactionTokenDrawTests
{
    private static readonly GoldfishCard Samwise = Read("Samwise Gamgee", "Legendary Creature — Halfling Peasant",
        "Whenever another nontoken creature you control enters, create a Food token.\n"
        + "Sacrifice three Foods: Return target historic card from your graveyard to your hand.",
        "{G}{W}", 2, 2, 2);

    private static readonly GoldfishCard Belladonna = Read("Belladonna Took", "Legendary Creature — Halfling Citizen",
        "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. "
        + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.",
        "{1}{W}", 2, 2, 2);

    /// <summary>Counts the draw from Belladonna's second resolution when Samwise makes a Food.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CastNext_SamwiseMakesBelladonnasSecondFood_CastsOnlyWhenPilotSurvives(int life, bool shouldCast)
    {
        var bear = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
        RunScenario(bear, [Samwise, Belladonna], caster =>
        {
            var belladonna = Assert.Single(caster.Player.Board, permanent => permanent.Card == Belladonna);
            Assert.Equal(1, caster.Player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(1, belladonna.BelladonnaResolutions);

            AssertCastBoundary(caster, life, shouldCast);
        });
    }

    /// <summary>Counts both Tribute draws when Harrow makes two Beasts through landfall.</summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void CastNext_HarrowMakesTwoBeastsThatTriggerTribute_CastsOnlyWhenPilotSurvives(int life, bool shouldCast)
    {
        var harrow = Read("Harrow", "Instant",
            "As an additional cost to cast this spell, sacrifice a land.\n"
            + "Search your library for up to two basic land cards, put them onto the battlefield, then shuffle.",
            "{2}{G}", 3);
        var baloths = Read("Rampaging Baloths", "Creature — Beast",
            "Trample\nLandfall — Whenever a land you control enters, you may create a 4/4 green Beast creature token.",
            "{4}{G}{G}", 6, 6, 6);
        var tribute = Read("Tribute to the World Tree", "Enchantment",
            "Whenever a creature you control enters, draw a card if its power is 3 or greater. "
            + "Otherwise, put two +1/+1 counters on it.", "{G}{G}{G}", 3);

        RunScenario(harrow, [baloths, tribute], caster => AssertCastBoundary(caster, life, shouldCast));
    }

    /// <summary>Credits Belladonna's first Food gain and charges the second Food draw.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void CastNext_BelladonnasEntryMakesTwoFoods_CastsOnlyWhenPilotSurvives(int life, bool shouldCast)
    {
        var peregrin = Read("Peregrin Took", "Legendary Creature — Halfling Citizen",
            "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead."
            + "\nSacrifice three Foods: Draw a card.", "{2}{G}", 3, 2, 3);

        RunScenario(Belladonna, [peregrin, Samwise], caster =>
        {
            Assert.Equal(0, caster.Player.ResourceTokenCount(GoldfishTokenType.Food));
            AssertCastBoundary(caster, life, shouldCast);
        });
    }

    private static void RunScenario(GoldfishCard spell, GoldfishCard[] ownBoard, Action<TableGame.Seat> verify)
    {
        const int landCount = 6;
        var forest = BasicLand("Forest", "G");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank],
            [spell, .. Enumerable.Repeat(forest, landCount - 1), BasicLand("Plains", "W"),
                .. ownBoard, .. Enumerable.Repeat(forest, 4)]);
        decks[0] = Deck([Blank], [Sheoldred]);

        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var caster = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != caster || game.Turn != 1)
            {
                return;
            }

            verified = true;
            var player = caster.Player;
            PrepareMana(player, landCount);
            var rival = game.Seats[0].Player;
            rival.Hand.Remove(1);
            rival.Resolve(1);

            for (int i = 0; i < ownBoard.Length; i++)
            {
                int id = landCount + 2 + i;
                int index = player.Library.IndexOf(id);
                if (index >= 0)
                {
                    player.SetAside(index);
                }

                player.Resolve(id);
            }

            verify(caster);
        });
        Assert.True(verified);
    }

    private static void AssertCastBoundary(TableGame.Seat caster, int life, bool shouldCast)
    {
        var player = caster.Player;
        caster.Life = life;
        Assert.Contains(1, player.Hand);
        int casts = player.SpellsCastThisTurn;
        var result = player.Policy.CastNext();

        if (shouldCast)
        {
            Assert.Equal(GoldfishCastResult.Progress, result);
            Assert.Equal(casts + 1, player.SpellsCastThisTurn);
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(1.0, caster.Life);
        }
        else
        {
            Assert.Equal(casts, player.SpellsCastThisTurn);
            Assert.Contains(1, player.Hand);
            Assert.Equal((double)life, caster.Life);
        }

        Assert.Null(caster.Loss);
    }
}
