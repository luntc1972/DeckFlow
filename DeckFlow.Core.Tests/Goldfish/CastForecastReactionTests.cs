using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks lethal cast boundaries for reactions to spells and their effects.</summary>
public sealed class CastForecastReactionTests
{
    private static readonly GoldfishCard Swamp = BasicLand("Swamp", "B");
    private static readonly GoldfishCard Mountain = BasicLand("Mountain", "R");
    private static readonly GoldfishCard Island = BasicLand("Island", "U");
    private static readonly GoldfishCard Plains = BasicLand("Plains", "W");
    private static readonly GoldfishCard Forest = BasicLand("Forest", "G");
    private static readonly GoldfishCard Bears = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
    private static readonly GoldfishCard Cutthroat = Read("Zulaport Cutthroat", "Creature — Human Rogue Ally",
        "Whenever this creature or another creature you control dies, each opponent loses 1 life and you gain 1 life.",
        "{1}{B}", 2, 1, 1);
    private static readonly GoldfishCard Kambal = Read("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
        "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.", "{1}{W}{B}", 3, 2, 3);
    private static readonly GoldfishCard Priest = Read("Marauding Blight-Priest", "Creature — Vampire Cleric",
        "Whenever you gain life, each opponent loses 1 life.", "{2}{B}", 3, 3, 2);
    private static readonly GoldfishCard Divination = Read("Divination", "Sorcery", "Draw two cards.", "{2}{U}", 3);
    private static readonly GoldfishCard Swords = Read("Swords to Plowshares", "Instant",
        "Exile target creature. Its controller gains life equal to its power.", "{W}", 1);
    private static readonly GoldfishCard Aesi = Read("Aesi, Tyrant of Gyre Strait", "Legendary Creature — Serpent",
        "You may play an additional land on each of your turns.\nWhenever a land you control enters, you may draw a card.",
        "{4}{G}{U}", 6, 5, 5);
    private static readonly GoldfishCard Carnival = Read("Carnival of Souls", "Enchantment",
        "Whenever a creature enters, you lose 1 life and add {B}.", "{1}{B}", 2);

    /// <summary>Budgets the Cutthroat's own death when Terminate destroys it.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithTerminateAndRivalCutthroat_BudgetsOneDeath(int life)
    {
        var terminate = Read("Terminate", "Instant", "Destroy target creature. It can't be regenerated.", "{B}{R}", 2);

        RunTable([terminate, Swamp, Mountain], 2,
            (game, caster) =>
            {
                game.Seats[0].Player.Resolve(1);
                AssertBoundary(caster, life, loss: 1);
            }, Cutthroat);
    }

    /// <summary>Budgets both deaths when Ignition kills the Cutthroat and its controller's other creature.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithIgnitionAndRivalCutthroat_BudgetsBothDeaths(int life)
    {
        var ignition = Read("Chandra's Ignition", "Sorcery",
            "Target creature you control deals damage equal to its power to each other creature and each opponent.", "{3}{R}{R}", 5);
        var courser = Read("Nessian Courser", "Creature — Centaur Warrior", "", "{2}{G}", 3, 3, 3);
        var raiders = Read("Mons's Goblin Raiders", "Creature — Goblin", "", "{R}", 1, 1, 1);

        RunWithRivalBoard([ignition, Mountain, Mountain, Mountain, Mountain, Mountain, courser], 5, [Cutthroat, raiders], caster =>
        {
            caster.Player.Resolve(7);
            AssertBoundary(caster, life, loss: 2);
        });
    }

    /// <summary>Budgets the Priest's loss trigger on top of Kambal's drain.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void CastNext_WithKambalAndBlightPriest_BudgetsBothDrains(int life)
    {
        RunWithRivalBoard([Divination, Island, Island, Island], 3, [Kambal, Priest],
            caster => AssertBoundary(caster, life, loss: 3));
    }

    /// <summary>Budgets Tenacity's loss for the full amount of life Kambal gains.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void CastNext_WithKambalAndEnduringTenacity_BudgetsTheAmountGained(int life)
    {
        var tenacity = Read("Enduring Tenacity", "Enchantment Creature — Snake Glimmer",
            "Whenever you gain life, target opponent loses that much life.\n"
            + "When Enduring Tenacity dies, if it was a creature, return it to the battlefield under its owner's control. "
            + "It's an enchantment. (It's not a creature.)", "{2}{B}{B}", 4, 4, 3);

        RunWithRivalBoard([Divination, Island, Island, Island, Bears], 3, [Kambal, tenacity], caster =>
        {
            // Tenacity targets the rival with the highest battlefield threat.
            caster.Player.Resolve(5);
            AssertBoundary(caster, life, loss: 4);
        });
    }

    /// <summary>Budgets the Priest's reaction to the exiled creature's controller gaining life.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithSwordsAndRivalLifeGainListener_BudgetsTheDrain(int life)
    {
        // Preserve the Priest's trigger while making the 2/2 the only eligible creature.
        var listener = Read("Blight-Priest stand-in", "Enchantment", Priest.OracleText, "{2}{B}", 3);

        RunWithRivalBoard([Swords, Plains], 1, [Bears, listener],
            caster => AssertBoundary(caster, life, loss: 1));
    }

    /// <summary>Budgets the Priest's reaction when Soul Warden sees the pilot's creature enter.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithRivalSoulWardenAndBlightPriest_BudgetsTheDrain(int life)
    {
        var warden = Read("Soul Warden", "Creature — Human Cleric", "Whenever another creature enters, you gain 1 life.",
            "{W}", 1, 1, 1);

        RunWithRivalBoard([Bears, Forest, Forest], 2, [warden, Priest],
            caster => AssertBoundary(caster, life, loss: 1));
    }

    /// <summary>Budgets Sheoldred's drain when the land found by Rampant Growth triggers Aesi.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithRampantGrowthAndAesi_BudgetsTheLandfallDraw(int life)
    {
        var growth = Read("Rampant Growth", "Sorcery",
            "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", "{1}{G}", 2);

        RunWithAesi(growth, 2, life);
    }

    /// <summary>Budgets one draw from the land put onto the battlefield by Kodama's Reach.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithKodamasReachAndAesi_BudgetsOnlyTheBattlefieldLand(int life)
    {
        var reach = Read("Kodama's Reach", "Sorcery — Arcane",
            "Search your library for up to two basic land cards, reveal those cards, put one onto the battlefield tapped "
            + "and the other into your hand, then shuffle.", "{2}{G}", 3);

        RunWithAesi(reach, 3, life);
    }

    /// <summary>Budgets one Carnival charge for each of the two Goblin tokens.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithDragonFodderAndCarnival_BudgetsBothTokens(int life)
    {
        var fodder = Read("Dragon Fodder", "Sorcery", "Create two 1/1 red Goblin creature tokens.", "{1}{R}", 2);

        RunWithCarnival(fodder, 2, caster => AssertBoundary(caster, life, loss: 2));
    }

    /// <summary>Budgets Carnival's charges for the Instigator and its Goblin token.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithGoblinInstigatorAndCarnival_BudgetsTheCreatureAndToken(int life)
    {
        var instigator = Read("Goblin Instigator", "Creature — Goblin Rogue",
            "When this creature enters, create a 1/1 red Goblin creature token.", "{1}{R}", 2, 1, 1);

        RunWithCarnival(instigator, 2, caster => AssertBoundary(caster, life, loss: 2));
    }

    /// <summary>Budgets the sacrifice draw from Intent before crediting Reclamation's life gain.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithDiabolicIntentAndReclamation_BudgetsTheSacrificeDraw(int life)
    {
        var intent = Read("Diabolic Intent", "Sorcery", "As an additional cost to cast this spell, sacrifice a creature.\n"
            + "Search your library for a card, put that card into your hand, then shuffle.", "{1}{B}", 2);
        var reclamation = Read("Moldervine Reclamation", "Enchantment",
            "Whenever a creature you control dies, you gain 1 life and draw a card.", "{3}{B}{G}", 5);

        RunTable(WithLibraryBasics([intent, Swamp, Swamp, reclamation, Bears]), 2, (game, caster) =>
        {
            caster.Player.Resolve(4);
            caster.Player.Resolve(5);
            game.Seats[0].Player.Resolve(1);
            AssertBoundary(caster, life, loss: 2, survivingLife: 2);
        }, Sheoldred);
    }

    /// <summary>Compares the forecast for a gifted draw with the Crawler's resolved life loss.</summary>
    [Fact]
    public void LifeLoss_WithDawnsTruceAndRivalPsychosisCrawler_CoversTheGiftDraw()
    {
        var truce = Read("Dawn's Truce", "Instant", "Gift a card\n"
            + "You and permanents you control gain hexproof until end of turn. "
            + "If the gift was promised, permanents you control also gain indestructible until end of turn.", "{1}{W}", 2);
        var crawler = Read("Psychosis Crawler", "Artifact Creature — Phyrexian Horror",
            "Psychosis Crawler's power and toughness are each equal to the number of cards in your hand.\n"
            + "Whenever you draw a card, each opponent loses 1 life.", "{5}", 5);

        RunTable([truce, Plains, Plains], 2, (game, caster) =>
        {
            // Seat zero is the first living rival and receives the gift.
            var rival = game.Seats[0].Player;
            rival.Resolve(1);
            int rivalHand = rival.Hand.Count;
            double startingLife = caster.Life;
            int forecast = GoldfishCastForecast.LifeLoss(caster.Player, 1);

            Assert.True(caster.Player.Cast(1));
            Assert.Equal(rivalHand + 1, rival.Hand.Count);
            double resolvedLoss = startingLife - caster.Life;
            Assert.Equal(1.0, resolvedLoss);
            Assert.True(forecast >= resolvedLoss, $"Forecast {forecast} was below resolved life loss {resolvedLoss}.");
        }, crawler);
    }

    /// <summary>Budgets Cutthroat's two deaths without charging for the Priest that died alongside it.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithDamnationAndBothRivalListeners_BudgetsOnlyTheDeathDrains(int life)
    {
        RunWithRivalBoard([Sweep("Damnation"), Swamp, Swamp, Swamp, Swamp], 4, [Cutthroat, Priest],
            caster => AssertBoundary(caster, life, loss: 2));
    }

    /// <summary>Allows a one-life pilot to exile Cutthroat without triggering its death ability.</summary>
    [Fact]
    public void CastNext_WithSwordsAndRivalCutthroat_CastsAtOneLife()
    {
        RunTable([Swords, Plains], 1, (game, caster) =>
        {
            var rival = game.Seats[0].Player;
            rival.Resolve(1);
            AssertBoundary(caster, life: 1, loss: 0);
            Assert.Empty(rival.Board);
        }, Cutthroat);
    }

    /// <summary>Allows a one-life pilot with Carnival to create a noncreature Treasure token.</summary>
    [Fact]
    public void CastNext_WithTreasureAndCarnival_CastsAtOneLife()
    {
        var strike = Read("Strike It Rich", "Sorcery", "Create a Treasure token.\nFlashback {2}{R}", "{R}", 1);

        RunWithCarnival(strike, 1, caster =>
        {
            AssertBoundary(caster, life: 1, loss: 0);
            Assert.Equal(1, caster.Player.ResourceTokenCount(GoldfishTokenType.Treasure));
        });
    }

    private static void AssertBoundary(TableGame.Seat caster, int life, int loss, int survivingLife = 1)
    {
        caster.Life = life;
        var player = caster.Player;
        if (life == loss)
        {
            int[] library = player.Library.ToArray();
            AssertHeld(caster);
            Assert.Equal(library, player.Library.ToArray());
        }
        else
        {
            player.Policy.CastNext();
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal((double)survivingLife, caster.Life);
        }

        Assert.Null(caster.Loss);
    }

    private static void RunWithAesi(GoldfishCard spell, int landCount, int life)
    {
        GoldfishCard[] opening = [spell, .. Enumerable.Repeat(Forest, landCount), Aesi];
        RunTable(WithLibraryBasics(opening), landCount, (game, caster) =>
        {
            caster.Player.Resolve(landCount + 2);
            game.Seats[0].Player.Resolve(1);
            AssertBoundary(caster, life, loss: 2);
        }, Sheoldred);
    }

    private static GoldfishCard[] WithLibraryBasics(GoldfishCard[] opening) =>
        [.. opening, .. Enumerable.Repeat(Blank, 8 - opening.Length), Forest, Forest];

    private static void RunWithCarnival(GoldfishCard spell, int landCount, Action<TableGame.Seat> verify)
    {
        RunTable([spell, .. Enumerable.Repeat(Mountain, landCount), Carnival], landCount, (_, caster) =>
        {
            caster.Player.Resolve(landCount + 2);
            verify(caster);
        });
    }

    private static void RunWithRivalBoard(GoldfishCard[] opening, int landCount, GoldfishCard[] rivalBoard,
        Action<TableGame.Seat> verify)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], opening);
        decks[0] = Deck([Blank], rivalBoard);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var caster = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != caster || game.Turn != 1 || verified)
            {
                return;
            }

            verified = true;
            PrepareMana(caster.Player, landCount);
            for (int id = 1; id <= rivalBoard.Length; id++)
            {
                game.Seats[0].Player.Resolve(id);
            }

            verify(caster);
        });
        Assert.True(verified);
    }

    /// <summary>Budgets both Carnival triggers from Gandalf's own entry.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithGandalfAndCarnival_BudgetsBothEntryTriggers(int life)
    {
        var gandalf = Read("Gandalf the White", "Legendary Creature — Avatar Wizard",
            "Flash\nYou may cast legendary spells and artifact spells as though they had flash.\n"
            + "If a legendary permanent or an artifact entering causes a triggered ability of a permanent you control to trigger, "
            + "that ability triggers an additional time.", "{3}{W}{W}", 5, 4, 5);

        RunTable([gandalf, Plains, Plains, Plains, Plains, Plains, Carnival], 5, (_, caster) =>
        {
            caster.Player.Resolve(7);
            AssertBoundary(caster, life, loss: 2);
        });
    }

    /// <summary>Budgets Reanimate's payment and the drain triggered by Authority's life gain.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void CastNext_WithReanimateAndRivalAuthority_BudgetsTheReturnedCreature(int life)
    {
        var reanimate = Read("Reanimate", "Sorcery",
            "Put target creature card from a graveyard onto the battlefield under your control. You lose life equal to its mana value.",
            "{B}", 1);
        var authority = Read("Authority of the Consuls", "Enchantment", "Creatures your opponents control enter tapped.\n"
            + "Whenever a creature an opponent controls enters, you gain 1 life.", "{W}", 1);
        var cleric = Read("Starscape Cleric", "Creature — Bat Cleric",
            "Offspring {2}{B} (You may pay an additional {2}{B} as you cast this spell. If you do, when it enters, create a 1/1 token copy of it.)\n"
            + "Flying\nWhenever you gain life, each opponent loses 1 life.", "{1}{B}", 2, 2, 1);

        RunWithRivalBoard([reanimate, Swamp, Bears], 1, [authority, cleric], caster =>
        {
            caster.Player.RecordGraveyardCard(3);
            AssertBoundary(caster, life, loss: 3);
        });
    }

    /// <summary>Budgets Carnival's loss for each Insect made when Divination draws two cards.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithDivinationAndTheLocustGod_BudgetsBothInsects(int life)
    {
        var locust = Read("The Locust God", "Legendary Creature — God",
            "Flying\nWhenever you draw a card, create a 1/1 blue and red Insect creature token with flying and haste.\n"
            + "{2}{U}{R}: Draw a card, then discard a card.\n"
            + "When The Locust God dies, return it to its owner's hand at the beginning of the next end step.", "{4}{U}{R}", 6, 4, 4);

        RunTable(WithLibraryBasics([Divination, Island, Island, Island, locust, Carnival]), 3, (_, caster) =>
        {
            caster.Player.Resolve(5);
            caster.Player.Resolve(6);
            AssertBoundary(caster, life, loss: 2);
        });
    }

    /// <summary>Budgets Carnival's loss for the Beast created by Rampant Growth's landfall.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithRampantGrowthAndRampagingBaloths_BudgetsTheBeast(int life)
    {
        var growth = Read("Rampant Growth", "Sorcery",
            "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", "{1}{G}", 2);
        var baloths = Read("Rampaging Baloths", "Creature — Beast",
            "Trample\nLandfall — Whenever a land you control enters, you may create a 4/4 green Beast creature token.", "{4}{G}{G}", 6, 6, 6);

        RunTable(WithLibraryBasics([growth, Forest, Forest, baloths, Carnival]), 2, (_, caster) =>
        {
            caster.Player.Resolve(4);
            caster.Player.Resolve(5);
            AssertBoundary(caster, life, loss: 1);
        });
    }

    /// <summary>Allows a paid Ballista to survive entry and leave its caster at one life.</summary>
    [Fact]
    public void CastNext_WithPaidWalkingBallistaAndReclamation_CastsAtOneLife()
    {
        var ballista = Read("Walking Ballista", "Artifact Creature — Construct",
            "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\n"
            + "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.", "{X}{X}", 0, 0, 0);
        var reclamation = Read("Moldervine Reclamation", "Enchantment",
            "Whenever a creature you control dies, you gain 1 life and draw a card.", "{3}{B}{G}", 5);

        RunTable(WithLibraryBasics([ballista, Swamp, Swamp, reclamation]), 2, (game, caster) =>
        {
            caster.Player.Resolve(4);
            game.Seats[0].Player.Resolve(1);
            AssertBoundary(caster, life: 1, loss: 0);
            Assert.Equal(1, Assert.Single(caster.Player.Board, permanent => permanent.Id == 1).PowerCounters);
        }, Sheoldred);
    }

    /// <summary>Budgets Archivist's life-gain reaction for spell and permanent-entry searches.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void CastNext_WithArchivistAndBlightPriest_BudgetsSearchReaction(bool entry, int life)
    {
        var search = entry
            ? Read("Encroaching Dragonstorm", "Enchantment",
                "When this enchantment enters, search your library for up to two basic land cards, put them onto the battlefield tapped, then shuffle.\n"
                + "When a Dragon you control enters, return this enchantment to its owner's hand.", "{3}{G}", 4)
            : SearchForTomorrow();
        int landCount = entry ? 4 : 3;

        RunWithRivalBoard(WithLibraryBasics([search, .. Enumerable.Repeat(Forest, landCount)]), landCount,
            [SearchArchivist(), Priest], caster => AssertBoundary(caster, life, loss: 1));
    }

    /// <summary>Allows a search at one life when Archivist's gain has no drain listener.</summary>
    [Fact]
    public void CastNext_WithArchivistAlone_SearchesAtOneLife()
    {
        RunWithRivalBoard(WithLibraryBasics([SearchForTomorrow(), Forest, Forest, Forest]), 3, [SearchArchivist()],
            caster => AssertBoundary(caster, life: 1, loss: 0));
    }

    /// <summary>Budgets per-card Feast reactions and per-hand Tinybones reactions to forced discards.</summary>
    [Theory]
    [InlineData(true, 2, 2)]
    [InlineData(true, 3, 2)]
    [InlineData(false, 3, 3)]
    [InlineData(false, 4, 3)]
    [InlineData(false, 2, 2)]
    [InlineData(false, 3, 2)]
    public void CastNext_WithForcedDiscards_BudgetsRivalDiscardReactions(bool chain, int life, int loss)
    {
        var tinybones = Read("Tinybones, Pocket Nuisance", "Legendary Creature — Skeleton Rogue",
            "When Tinybones enters, each opponent discards a card.\n"
            + "Whenever a player discards one or more cards, Tinybones deals 1 damage to each opponent.", "{B}", 1, 1, 1);
        if (chain)
        {
            var smog = Read("Chain of Smog", "Sorcery",
                "Target player discards two cards. That player may copy this spell and may choose a new target for that copy.", "{1}{B}", 2);
            var feast = Read("Feast of Sanity", "Enchantment",
                "Whenever you discard a card, this enchantment deals 1 damage to any target and you gain 1 life.", "{3}{B}", 4);

            RunWithRivalBoard([smog, Swamp, Swamp, Bears], 2, [feast, Blank, Blank], caster =>
            {
                caster.Player.Resolve(4);
                caster.Game.Seats[1].Player.Hand.Clear();
                caster.Game.Seats[3].Player.Hand.Clear();
                AssertBoundary(caster, life, loss);
            });
            return;
        }

        RunTable([tinybones, Swamp], 1, (game, caster) =>
        {
            var rival = game.Seats[0].Player;
            // Seed the listener without firing its own entry discard against the test cast.
            rival.Board.Add(new GoldfishPlayer.Permanent(tinybones, 1, game.Turn, false, false, tinybones.Power));
            if (loss == 2)
            {
                game.Seats[3].Player.Hand.Clear();
            }

            AssertBoundary(caster, life, loss);
        }, tinybones);
    }

    /// <summary>Budgets Tenacity's life-gain drain after it returns from a single or simultaneous death.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    public void CastNext_WithDyingEnduringTenacity_BudgetsItsReturnedEnchantment(bool ignition, int life)
    {
        var tenacity = Read("Enduring Tenacity", "Enchantment Creature — Snake Glimmer",
            "Whenever you gain life, target opponent loses that much life.\n"
            + "When Enduring Tenacity dies, if it was a creature, return it to the battlefield under its owner's control. "
            + "It's an enchantment. (It's not a creature.)", "{2}{B}{B}", 4, 4, 3);
        var bloodwitch = Read("Vengeful Bloodwitch", "Creature — Vampire Warlock",
            "Whenever this creature or another creature you control dies, target opponent loses 1 life and you gain 1 life.",
            "{1}{B}", 2, 1, 1);
        var courser = Read("Nessian Courser", "Creature — Centaur Warrior", "", "{2}{G}", 3, 3, 3);
        var removal = ignition
            ? Read("Chandra's Ignition", "Sorcery",
                "Target creature you control deals damage equal to its power to each other creature and each opponent.", "{3}{R}{R}", 5)
            : Read("Disenchant", "Instant", "Destroy target artifact or enchantment.", "{1}{W}", 2);
        int landCount = ignition ? 5 : 2;

        RunWithRivalBoard([removal, .. Enumerable.Repeat(ignition ? Mountain : Plains, landCount), courser],
            landCount, [bloodwitch, tenacity], caster =>
            {
                caster.Player.Resolve(landCount + 2);
                AssertBoundary(caster, life, loss: ignition ? 4 : 2);
            });
    }

    /// <summary>Budgets Chulane's draw and the landfall draw it enables.</summary>
    [Theory]
    [InlineData(false, 4)]
    [InlineData(false, 5)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    public void CastNext_WithChulaneAndLandfall_BudgetsBothDrawReactions(bool tatyova, int life)
    {
        var chulane = Read("Chulane, Teller of Tales", "Legendary Creature — Human Druid",
            "Vigilance\nWhenever you cast a creature spell, draw a card, then you may put a land card from your hand onto the battlefield.\n"
            + "{3}, {T}: Return target creature you control to its owner's hand.", "{2}{G}{W}{U}", 5, 2, 4);
        var landfall = tatyova
            ? Read("Tatyova, Benthic Druid", "Legendary Creature — Merfolk Druid",
                "Landfall — Whenever a land you control enters, you gain 1 life and draw a card.", "{3}{G}{U}", 5, 3, 3)
            : Aesi;

        RunTable([Bears, Forest, Forest, chulane, landfall, Blank, Blank, Forest, Forest, Forest], 2, (game, caster) =>
        {
            caster.Player.Resolve(4);
            caster.Player.Resolve(5);
            game.Seats[0].Player.Resolve(1);
            // Both draws cost two life. Tatyova gains one before her draw.
            AssertBoundary(caster, life, loss: 4, survivingLife: tatyova ? 2 : 1);
        }, Sheoldred);
    }

    /// <summary>Creates a resolution tutor used by the Archivist fixtures.</summary>
    private static GoldfishCard SearchForTomorrow() => Read("Search for Tomorrow", "Sorcery",
        "Search your library for a basic land card, put it onto the battlefield, then shuffle.\nSuspend 2—{G}", "{2}{G}", 3);

    /// <summary>Creates the opponent-search listener shared by the search fixtures.</summary>
    private static GoldfishCard SearchArchivist() => Read("Archivist of Oghma", "Creature — Halfling Cleric",
        "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2, 2, 2);
}
