using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class ForecastGapTests
{
    private static readonly GoldfishCard Plains = BasicLand("Plains", "W");
    internal static readonly GoldfishCard Island = BasicLand("Island", "U");
    internal static readonly GoldfishCard Swamp = BasicLand("Swamp", "B");
    internal static readonly GoldfishCard Mountain = BasicLand("Mountain", "R");
    internal static readonly GoldfishCard Forest = BasicLand("Forest", "G");
    private static readonly GoldfishCard Cutthroat = Read("Zulaport Cutthroat", "Creature — Human Rogue Ally",
        "Whenever this creature or another creature you control dies, each opponent loses 1 life and you gain 1 life.",
        "{1}{B}", 2, 2, 2);
    private static readonly GoldfishCard EnterpriseC = Read("U.S.S. Enterprise-C, Time-Tossed",
        "Legendary Artifact — Spacecraft",
        "When U.S.S. Enterprise-C enters or dies, you may discard your hand. If you do, draw a card for each card discarded this way."
        + "\nStation\n3+ | Flying", "{5}", 5, 6, 6);
    private static readonly GoldfishCard Belladonna = Read("Belladonna Took", "Legendary Creature — Halfling Citizen",
        "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. "
        + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.",
        "{1}{W}", 2, 2, 2);
    internal static readonly GoldfishCard Carnival = Read("Carnival of Souls", "Enchantment",
        "Whenever a creature enters, you lose 1 life and add {B}.", "{1}{B}", 2);
    internal static readonly GoldfishCard DarkRitual = Read("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1);

    /// <summary>Budgets the rival Cutthroat death only when Enterprise-E will sweep it.</summary>
    [Theory]
    [InlineData(true, 1, false)]
    [InlineData(true, 2, true)]
    [InlineData(false, 1, true)]
    public void CastNext_EnterpriseESweep_BudgetsTappedCutthroat(bool tapped, int life, bool shouldCast)
    {
        var enterprise = Read("U.S.S. Enterprise-E, Sovereign", "Legendary Artifact — Spacecraft",
            "When this Spacecraft enters, destroy all tapped creatures.\nStation", "{4}{W}", 5, 4, 4);
        RunScenario([enterprise], [Plains, Plains, Plains, Plains, Plains], [], Cutthroat, (pilot, rival) =>
        {
            var cutthroat = Assert.Single(rival.Player.Board);
            cutthroat.Tapped = tapped;

            AssertCastBoundary(pilot, () => pilot.Player.Hand.Contains(1), life, shouldCast, finalLife: 1);
            Assert.Equal(tapped && shouldCast, cutthroat.Removed);
        });
    }

    /// <summary>Budgets the replacement draw from Enterprise-C dying as Intent's sacrifice.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CastNext_DiabolicIntent_BudgetsEnterpriseCDeathDraw(int life, bool shouldCast)
    {
        var intent = Read("Diabolic Intent", "Sorcery",
            "As an additional cost to cast this spell, sacrifice a creature.\n"
            + "Search your library for a card, put that card into your hand, then shuffle.", "{1}{B}", 2);
        RunScenario([intent, Blank], [Swamp, Swamp], [EnterpriseC], Sheoldred, (pilot, _) =>
        {
            var ship = Assert.Single(pilot.Player.Board, permanent => permanent.Card == EnterpriseC);
            ship.Charge = 3;
            Assert.True(ship.Creature);

            AssertCastBoundary(pilot, () => pilot.Player.Hand.Contains(1), life, shouldCast, finalLife: 1);
            Assert.Equal(shouldCast, ship.Removed);
            Assert.Equal(!shouldCast, pilot.Player.Hand.Contains(2));
        });
    }

    /// <summary>Budgets the replacement draw from Enterprise-C dying to Ignition.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CastNext_ChandrasIgnition_BudgetsEnterpriseCDeathDraw(int life, bool shouldCast)
    {
        var ignition = Read("Chandra's Ignition", "Sorcery",
            "Target creature you control deals damage equal to its power to each other creature and each opponent.",
            "{3}{R}{R}", 5);
        var wurm = Read("Greater Sandwurm", "Creature — Wurm", "", "{5}{G}{G}", 7, 7, 7);
        RunScenario([ignition, Blank], [Mountain, Mountain, Mountain, Mountain, Mountain], [EnterpriseC, wurm],
            Sheoldred, (pilot, rival) =>
            {
                var ship = Assert.Single(pilot.Player.Board, permanent => permanent.Card == EnterpriseC);
                ship.Charge = 3;
                Assert.True(ship.Creature);
                var source = Assert.Single(pilot.Player.Board, permanent => permanent.Card == wurm);
                var sheoldred = Assert.Single(rival.Player.Board);
                sheoldred.PowerCounters = 3;

                AssertCastBoundary(pilot, () => pilot.Player.Hand.Contains(1), life, shouldCast, finalLife: 1);
                Assert.Equal(shouldCast, ship.Removed);
                Assert.Equal(!shouldCast, pilot.Player.Hand.Contains(2));
                Assert.False(source.Removed);
                Assert.False(sheoldred.Removed);
            });
    }

    /// <summary>Budgets the targeted Cutthroat death when Terminate is cast as a response.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void TryInstantRemoval_Terminate_BudgetsTargetDeath(int life, bool shouldCast)
    {
        var terminate = Read("Terminate", "Instant", "Destroy target creature. It can't be regenerated.", "{B}{R}", 2);
        RunScenario([terminate], [Swamp, Mountain], [], Cutthroat, (pilot, rival) =>
        {
            var cutthroat = Assert.Single(rival.Player.Board);
            pilot.Life = life;
            int casts = pilot.Player.SpellsCastThisTurn;

            Assert.Equal(shouldCast, TableGame.TryInstantRemoval(pilot, rival, cutthroat));
            Assert.Equal(casts + (shouldCast ? 1 : 0), pilot.Player.SpellsCastThisTurn);
            Assert.Equal(!shouldCast, pilot.Player.Hand.Contains(1));
            Assert.Equal(shouldCast, cutthroat.Removed);
            Assert.Equal(shouldCast ? 1.0 : life, pilot.Life);
            Assert.Null(pilot.Loss);
        });
    }

    /// <summary>Budgets the Aesi draw from Janice's land only when the entering creature is the commander.</summary>
    [Theory]
    [InlineData(true, 2, false)]
    [InlineData(true, 3, true)]
    [InlineData(false, 1, true)]
    public void CastNext_JaniceRand_BudgetsCommanderLandfall(bool commander, int life, bool shouldCast)
    {
        var creature = Read("Test Commander", "Legendary Creature — Bear", "", "{1}{G}", 2, 2, 2);
        var janice = Read("Janice Rand, Essential Aide", "Legendary Creature — Human Officer",
            "Whenever a commander you control enters or attacks, put a +1/+1 counter on it, then "
            + "reveal cards from the top of your library until you reveal a land card. Put that card onto the battlefield "
            + "tapped and the rest on the bottom of your library in a random order.", "{1}{W}", 2, 2, 2);
        var aesi = Read("Aesi, Tyrant of Gyre Strait", "Legendary Creature — Serpent",
            "You may play an additional land on each of your turns.\n"
            + "Whenever a land you control enters, you may draw a card.", "{4}{G}{U}", 6, 5, 5);
        RunScenario(commander ? [] : [creature], [Forest, Forest], [janice, aesi], Sheoldred, (pilot, _) =>
        {
            var player = pilot.Player;
            int landId = player.TopCard;
            Assert.True(player.Card(landId).IsLand);

            AssertCastBoundary(pilot,
                () => commander ? !player.Board.Any(permanent => permanent.Id == 0) : player.Hand.Contains(1),
                life, shouldCast, finalLife: 1);
            Assert.Equal(commander && shouldCast, player.Board.Any(permanent => permanent.Id == landId && permanent.Tapped));
        }, commander: commander ? creature : null, libraryTop: Forest);
    }

    /// <summary>Budgets Belladonna's second resolution only when the Doctor permits the cast from the library.</summary>
    [Theory]
    [InlineData(true, 2, false)]
    [InlineData(true, 3, true)]
    [InlineData(false, 1, true)]
    public void CastNext_FourthDoctor_BudgetsTopCastFood(bool fromTop, int life, bool shouldCast)
    {
        var doctor = Read("The Fourth Doctor", "Legendary Creature — Time Lord Doctor",
            "You may look at the top card of your library any time.\n"
            + "Would You Like A...? — Once each turn, you may play a historic land or cast a historic spell "
            + "from the top of your library. When you do, create a Food token.", "{2}{G}{U}", 4, 2, 2);
        var monument = Read("Test Hero", "Legendary Creature — Human", "", "{G}", 1, 1, 1);
        RunScenario(fromTop ? [] : [monument], [Forest], [doctor, Belladonna], Sheoldred, (pilot, _) =>
        {
            var player = pilot.Player;
            player.MakeTokens(GoldfishTokenType.Food, 1);
            var belladonna = Assert.Single(player.Board, permanent => permanent.Card == Belladonna);
            Assert.Equal(1, belladonna.BelladonnaResolutions);
            int spellId = fromTop ? player.TopCard : 1;
            Assert.Same(monument, player.Card(spellId));

            AssertCastBoundary(pilot, () => fromTop ? player.TopCard == spellId : player.Hand.Contains(spellId),
                life, shouldCast, finalLife: 1);
            Assert.Equal(fromTop && shouldCast ? 2 : 1, belladonna.BelladonnaResolutions);
        }, libraryTop: fromTop ? monument : null);
    }

    /// <summary>Budgets Belladonna's gain and draw when Gandalf doubles Spot's Food.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void CastNext_GandalfAndSpot_BudgetsBothBelladonnaResolutions(int life, bool shouldCast)
    {
        var gandalf = Read("Gandalf the White", "Legendary Creature — Avatar Wizard",
            "Flash\nYou may cast legendary spells and artifact spells as though they had flash.\n"
            + "If a legendary permanent or an artifact entering causes a triggered ability of a permanent "
            + "you control to trigger, that ability triggers an additional time.", "{3}{W}{W}", 5, 4, 5);
        var spot = Read("Spot, Felis catus", "Legendary Creature — Cat",
            "Whenever Spot or another legendary permanent you control enters, create a Food token.", "{1}{W}", 2, 1, 1);
        var legend = Read("Test Legend", "Legendary Creature — Bear", "", "{G}", 1, 2, 2);
        RunScenario([legend], [Forest], [gandalf, spot, Belladonna], Sheoldred, (pilot, _) =>
        {
            var player = pilot.Player;
            var belladonna = Assert.Single(player.Board, permanent => permanent.Card == Belladonna);
            belladonna.BelladonnaResolutions = 0;
            int food = player.ResourceTokenCount(GoldfishTokenType.Food);

            AssertCastBoundary(pilot, () => player.Hand.Contains(1), life, shouldCast, finalLife: 1);
            Assert.Equal(food + (shouldCast ? 2 : 0), player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(shouldCast ? 2 : 0, belladonna.BelladonnaResolutions);
        });
    }

    /// <summary>Budgets Carnival's charges for both the Locust God and the Insect made by Tribute's draw.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CastNext_LocustGod_BudgetsCarnivalOnDrawToken(int life, bool shouldCast)
    {
        var locust = Read("The Locust God", "Legendary Creature — God",
            "Flying\nWhenever you draw a card, create a 1/1 blue and red Insect creature token with flying and haste.",
            "{4}{U}{R}", 6, 4, 4);
        var tribute = Read("Tribute to the World Tree", "Enchantment",
            "Whenever a creature you control enters, draw a card if its power is 3 or greater. "
            + "Otherwise, put two +1/+1 counters on it.", "{G}{G}{G}", 3);
        RunScenario([locust], [Island, Mountain, Forest, Forest, Forest, Forest], [Carnival, tribute], null,
            (pilot, _) => AssertCastBoundary(pilot, () => pilot.Player.Hand.Contains(1), life, shouldCast, finalLife: 1));
    }

    /// <summary>Counts Carnival's second charge when Kraken's draw reaction makes a Tentacle.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CastNext_NadirKraken_BudgetsModeledCarnivalCharge(int life, bool shouldCast)
    {
        var kraken = Read("Nadir Kraken", "Creature — Kraken",
            "Whenever you draw a card, you may pay {1}. If you do, put a +1/+1 counter on this creature "
            + "and create a 1/1 blue Tentacle creature token.", "{1}{U}{U}", 3, 2, 3);
        var soul = Read("Soul of the Harvest", "Creature — Elemental",
            "Trample\nWhenever another nontoken creature you control enters, you may draw a card.", "{4}{G}{G}", 6, 6, 6);
        RunScenario([kraken], [Island, Island, Forest, Forest], [soul, Carnival], null, (pilot, _) =>
        {
            var player = pilot.Player;
            int cards = player.Library.Length;
            AssertCastBoundary(pilot, () => player.Hand.Contains(1), life, shouldCast, finalLife: 1);
            Assert.Equal(cards - (shouldCast ? 1 : 0), player.Library.Length);
        });
    }

    /// <summary>Uses the Treasure from Pyretic Ritual to unlock Dark Ritual and cast Dark Prophecy.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_RitualPlan_UsesStormKilnTreasure(bool hasArtist)
    {
        var artist = Read("Storm-Kiln Artist", "Creature — Dwarf Shaman",
            "Storm-Kiln Artist gets +1/+0 for each artifact you control.\n"
            + "Magecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token.",
            "{3}{R}", 4, 2, 2);
        var pyretic = Read("Pyretic Ritual", "Instant", "Add {R}{R}{R}.", "{1}{R}", 2);
        var prophecy = Read("Dark Prophecy", "Enchantment",
            "Whenever a creature you control dies, you draw a card and you lose 1 life.", "{B}{B}{B}", 3);
        RunScenario([pyretic, DarkRitual, prophecy], [Mountain, Forest, Mountain], hasArtist ? [artist] : [], null,
            (pilot, _) =>
            {
                var player = pilot.Player;
                int casts = player.SpellsCastThisTurn;

                Assert.Equal(hasArtist, player.Policy.CastNext() == GoldfishCastResult.Progress);
                Assert.Equal(casts + (hasArtist ? 3 : 0), player.SpellsCastThisTurn);
                Assert.Equal(hasArtist, player.Board.Any(permanent => permanent.Card == prophecy));
                if (hasArtist)
                {
                    Assert.Empty(player.Hand);
                }
                else
                {
                    Assert.Equal(new[] { 1, 2, 3 }, player.Hand);
                }
            });
    }

    /// <summary>Pays the ritual's Rhystic tax only when a Swamp is spare and still casts the five-mana creature.</summary>
    [Theory]
    [InlineData(3, 2)]
    [InlineData(4, 1)]
    public void CastNext_RitualDrawTax_PreservesManaForCreature(int swampCount, int rivalDraws)
    {
        var study = Read("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3);
        var creature = Read("Test Brute", "Creature — Beast", "", "{4}{B}", 5, 5, 5);
        RunScenario([DarkRitual, creature], Enumerable.Repeat(Swamp, swampCount).ToArray(), [], study, (pilot, rival) =>
        {
            var player = pilot.Player;
            int casts = player.SpellsCastThisTurn;
            int rivalCards = rival.Player.Library.Length;

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(casts + 2, player.SpellsCastThisTurn);
            Assert.Empty(player.Hand);
            Assert.Contains(player.Board, permanent => permanent.Card == creature);
            Assert.Equal(rivalCards - rivalDraws, rival.Player.Library.Length);
        });
    }

    internal static void RunScenario(GoldfishCard[] hand, GoldfishCard[] lands, GoldfishCard[] ownBoard,
        GoldfishCard? rivalCard, Action<TableGame.Seat, TableGame.Seat> verify, GoldfishCard? commander = null,
        GoldfishCard? libraryTop = null)
    {
        GoldfishCard[] fixtures = [.. hand, .. lands, .. ownBoard];
        // Keep the designated top card beyond the opening hand and the first turn's draw.
        int topId = Math.Max(fixtures.Length, 8) + 1;
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander ?? Blank],
            [.. fixtures, .. Enumerable.Repeat(Blank, topId - 1 - fixtures.Length), libraryTop ?? Blank]);
        if (rivalCard is not null)
        {
            decks[0] = Deck([Blank], [rivalCard]);
        }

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

            verified = true;
            var player = pilot.Player;
            player.Hand.Clear();
            for (int id = 1; id < topId; id++)
            {
                int index = player.Library.IndexOf(id);
                if (index >= 0)
                {
                    player.SetAside(index);
                }
            }

            for (int id = hand.Length + 1; id <= hand.Length + lands.Length; id++)
            {
                player.EnterLand(id);
            }

            for (int id = hand.Length + lands.Length + 1; id <= fixtures.Length; id++)
            {
                player.Resolve(id);
            }

            if (rivalCard is not null)
            {
                rival.Player.Hand.Remove(1);
                rival.Player.Resolve(1);
            }

            player.Hand.AddRange(Enumerable.Range(1, hand.Length));
            verify(pilot, rival);
        });
        Assert.True(verified);
    }

    internal static void AssertCastBoundary(TableGame.Seat pilot, Func<bool> atOrigin, int life, bool shouldCast,
        int finalLife)
    {
        var player = pilot.Player;
        pilot.Life = life;
        Assert.True(atOrigin());
        int casts = player.SpellsCastThisTurn;

        Assert.Equal(shouldCast, player.Policy.CastNext() == GoldfishCastResult.Progress);
        Assert.Equal(casts + (shouldCast ? 1 : 0), player.SpellsCastThisTurn);
        Assert.Equal(!shouldCast, atOrigin());
        Assert.Equal((double)(shouldCast ? finalLife : life), pilot.Life);
        Assert.Null(pilot.Loss);
    }
}
