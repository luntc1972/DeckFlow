using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks that casting reserves enough life for the permanents and triggers a spell creates.</summary>
public sealed class CastForecastPlacementTests
{
    private static readonly GoldfishCard Carnival = Read("Carnival of Souls", "Enchantment",
        "Whenever a creature enters, you lose 1 life and add {B}.", "{1}{B}", 2);
    private static readonly GoldfishCard Visionary = Read("Elvish Visionary", "Creature — Elf Shaman",
        "When this creature enters, draw a card.", "{1}{G}", 2, 1, 1);
    private static readonly GoldfishCard Rager = Read("Phyrexian Rager", "Creature — Phyrexian Horror",
        "When this creature enters, you draw a card and you lose 1 life.", "{2}{B}", 3, 2, 2);
    private static readonly GoldfishCard Tinybones = Read("Tinybones, Pocket Nuisance", "Legendary Creature",
        "When Tinybones enters, each opponent discards a card.\n"
        + "Whenever a player discards one or more cards, Tinybones deals 1 damage to each opponent.", "{B}", 1, 1, 1);
    private static readonly GoldfishCard Bear = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
    private static readonly GoldfishCard Ornithopter = Read("Ornithopter", "Artifact Creature — Thopter",
        "Flying", "{0}", 0, 0, 2);
    private static readonly GoldfishCard Finale = Read("Finale of Devastation", "Sorcery",
        "Search your library and/or graveyard for a creature card with mana value X or less and put it onto the battlefield. "
        + "If you search your library this way, shuffle. If X is 10 or more, creatures you control get +X/+X and gain haste until end of turn.",
        "{X}{G}{G}", 2);
    private static readonly GoldfishCard AnimateDead = Read("Animate Dead", "Enchantment — Aura",
        "Enchant creature card in a graveyard\n"
        + "When this Aura enters, if it's on the battlefield, it loses \"enchant creature card in a graveyard\" and gains "
        + "\"enchant creature put onto the battlefield with this Aura.\" Return enchanted creature card to the battlefield under your control "
        + "and attach this Aura to it. When this Aura leaves the battlefield, that creature's controller sacrifices it.\n"
        + "Enchanted creature gets -1/-0.", "{1}{B}", 2);

    /// <summary>Reserves one life for Carnival when a tutor puts a creature directly onto the battlefield.</summary>
    [Theory]
    [InlineData("Finale of Devastation", 1)]
    [InlineData("Finale of Devastation", 2)]
    [InlineData("Whir of Invention", 1)]
    [InlineData("Whir of Invention", 2)]
    [InlineData("Chord of Calling", 1)]
    [InlineData("Chord of Calling", 2)]
    public void CastNext_WithBattlefieldCreatureTutor_BudgetsCarnivalLoss(string name, int life)
    {
        var (spell, land, target) = name switch
        {
            "Whir of Invention" => (Read(name, "Instant",
                "Improvise (Your artifacts can help cast this spell. Each artifact you tap after you're done activating mana abilities pays for {1}.)\n"
                + "Search your library for an artifact card with mana value X or less, put it onto the battlefield, then shuffle.",
                "{X}{U}{U}{U}", 3), BasicLand("Island", "U"), Ornithopter),
            "Chord of Calling" => (Read(name, "Instant",
                "Convoke (Your creatures can help cast this spell. Each creature you tap while casting this spell pays for {1} or one mana of that creature's color.)\n"
                + "Search your library for a creature card with mana value X or less, put it onto the battlefield, then shuffle.",
                "{X}{G}{G}{G}", 3), BasicLand("Forest", "G"), Ornithopter),
            _ => (Finale, BasicLand("Forest", "G"), Bear),
        };
        RunScenario(spell, land, [Carnival], [], [target], (_, caster) =>
        {
            Assert.Contains(10, caster.Player.Library.ToArray());
            AssertBoundary(caster, life, loss: 1);
            Assert.Equal(life > 1, caster.Player.Board.Exists(p => p.Id == 10));
        });
    }

    /// <summary>Reserves two life for Sheoldred when Finale returns a creature that draws on entry.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithFinaleFromGraveyard_BudgetsVisionaryDraw(int life)
    {
        RunScenario(Finale, BasicLand("Forest", "G"), [], [Sheoldred], [Visionary], (_, caster) =>
        {
            PutInGraveyard(caster.Player, 10);
            AssertBoundary(caster, life, loss: 2);
            Assert.Equal(life > 2, caster.Player.Board.Exists(p => p.Id == 10));
        });
    }

    /// <summary>Reserves one life for Phyrexian Rager's own entry trigger from either zone Finale searches.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void CastNext_WithFinalePuttingRagerOntoBattlefield_BudgetsRagerLifeLoss(bool fromGraveyard, int life)
    {
        RunScenario(Finale, BasicLand("Forest", "G"), [], [], [Rager], (_, caster) =>
        {
            if (fromGraveyard)
            {
                PutInGraveyard(caster.Player, 10);
            }

            AssertBoundary(caster, life, loss: 1);
            Assert.Equal(life > 1, caster.Player.Board.Exists(p => p.Id == 10));
        });
    }

    /// <summary>Reserves life for entry and immediate death triggers caused by Animate Dead.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void CastNext_WithAnimateDead_BudgetsReturnedCreatureTriggers(bool returnsBallista, int life)
    {
        var listener = returnsBallista
            ? Read("Dark Prophecy", "Enchantment",
                "Whenever a creature you control dies, you draw a card and you lose 1 life.", "{B}{B}{B}", 3)
            : Carnival;
        var target = returnsBallista
            ? Read("Walking Ballista", "Artifact Creature — Construct",
                "This creature enters with X +1/+1 counters on it.\n"
                + "{4}: Put a +1/+1 counter on this creature.\n"
                + "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.",
                "{X}{X}", 0, 0, 0)
            : Bear;
        RunScenario(AnimateDead, BasicLand("Swamp", "B"), [listener], [], [target], (_, caster) =>
        {
            PutInGraveyard(caster.Player, 10);
            int librarySize = caster.Player.Library.Length;
            AssertBoundary(caster, life, loss: 1);
            Assert.Equal(life > 1 && !returnsBallista, caster.Player.Board.Exists(p => p.Id == 10));
            Assert.Equal(librarySize - (life > 1 && returnsBallista ? 1 : 0), caster.Player.Library.Length);
        });
    }

    /// <summary>Reserves one life for the rival Tinybones when the pilot's copy causes one discard.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void CastNext_WithTinybonesEnteringAgainstRivalTinybones_BudgetsDiscardDamage(bool animateDead, int life)
    {
        var spell = animateDead ? AnimateDead : Finale;
        var land = animateDead ? BasicLand("Swamp", "B") : BasicLand("Forest", "G");
        RunScenario(spell, land, [], [Tinybones], [Tinybones], (game, caster) =>
        {
            // The rival's own entry made the pilot discard the spell under test.
            caster.Player.TakeFromGraveyard(1);
            caster.Player.Hand.Add(1);
            if (animateDead)
            {
                PutInGraveyard(caster.Player, 10);
            }

            var rival = game.Seats[0];
            // Only this rival discards, so their Tinybones deals exactly one damage to the pilot.
            game.Seats[1].Player.Hand.Clear();
            game.Seats[3].Player.Hand.Clear();
            Assert.NotEmpty(rival.Player.Hand);

            AssertBoundary(caster, life, loss: 1);
            Assert.Equal(life > 1, caster.Player.Board.Exists(p => p.Id == 10));
        });
    }

    /// <summary>Reserves life for the creature that Rebirth returns during the same turn's sweep.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithSweepAfterMalakirRebirth_BudgetsCarnivalLoss(int life)
    {
        var rebirth = Read("Malakir Rebirth // Malakir Mire", "Instant",
            "Choose target creature. You lose 2 life. Until end of turn, that creature gains "
            + "\"When this creature dies, return it to the battlefield tapped under its owner's control.\"",
            "{B}", 1);
        var rivalCreature = Read("Spined Wurm", "Creature — Wurm", "", "{4}{G}", 5, 5, 4);
        RunScenario(rebirth, BasicLand("Swamp", "B"), [Carnival, Bear], [rivalCreature, rivalCreature], [Sweep("Damnation")], (game, caster) =>
        {
            caster.Life = life + 2;
            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(1, caster.Player.Hand);
            Assert.Equal((double)life, caster.Life);

            caster.Player.SetAside(caster.Player.Library.IndexOf(10));
            caster.Player.Hand.Add(10);
            AssertBoundary(caster, life, loss: 1, spellId: 10);
            Assert.Contains(caster.Player.Board, p => p.Id == 9);
            Assert.Equal(life > 1, caster.Player.Board.Single(p => p.Id == 9).Tapped);
            Assert.Equal(life > 1 ? 0 : 2, game.Seats[0].Player.Board.Count);
        });
    }

    private static readonly GoldfishCard Belladonna = Read("Belladonna Took", "Legendary Creature — Halfling Citizen",
        "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. "
        + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.",
        "{1}{W}", 2, 2, 2);

    /// <summary>Uses the life gained on the first token before budgeting the second token's draw.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void CastNext_WithBelladonnaAndMultipleTokens_BudgetsNetLifeLoss(bool siegeGang, int life)
    {
        var spell = siegeGang
            ? Read("Siege-Gang Commander", "Creature — Goblin",
                "When this creature enters, create three 1/1 red Goblin creature tokens.\n"
                + "{1}{R}, Sacrifice a Goblin: This creature deals 2 damage to any target.", "{3}{R}{R}", 5, 2, 2)
            : Read("Krenko's Command", "Sorcery", "Create two 1/1 red Goblin creature tokens.", "{1}{R}", 2);
        RunScenario(spell, BasicLand("Mountain", "R"), [Belladonna], [Sheoldred], [], (_, caster) =>
        {
            int librarySize = caster.Player.Library.Length;
            AssertBoundary(caster, life, loss: 1);
            Assert.Equal(librarySize - (life > 1 ? 1 : 0), caster.Player.Library.Length);
        });
    }

    /// <summary>Budgets a single token's draw only when it is Belladonna's second resolution this turn.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 1)]
    public void CastNext_WithBelladonnaAlreadyTriggered_BudgetsOnlySecondResolution(int priorTokens, int life)
    {
        var instigator = Read("Goblin Instigator", "Creature — Goblin Rogue",
            "When this creature enters, create a 1/1 red Goblin creature token.", "{1}{R}", 2, 1, 1);
        RunScenario(instigator, BasicLand("Mountain", "R"), [Belladonna], [Sheoldred], [], (_, caster) =>
        {
            caster.Player.MakeTokens(GoldfishTokenType.Food, priorTokens);
            int librarySize = caster.Player.Library.Length;
            int loss = priorTokens == 1 ? 2 : 0;
            AssertBoundary(caster, life, loss);
            Assert.Equal(librarySize - (loss == 2 && life > loss ? 1 : 0), caster.Player.Library.Length);
        });
    }

    /// <summary>Reserves life for Cutthroat when Defiant destroys a rival's artifact creature on entry.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithDefiantEntry_BudgetsRivalDeathDrain(int life)
    {
        var defiant = Read("U.S.S. Defiant, Tough Little Ship", "Legendary Artifact — Spacecraft",
            "When U.S.S. Defiant enters, destroy up to one target artifact or enchantment.\n"
            + "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. "
            + "Station only as a sorcery. It's an artifact creature at 5+.)\n5+ | Flying, hexproof", "{6}", 6, 7, 4);
        var cutthroat = Read("Zulaport Cutthroat", "Creature — Human Rogue Ally",
            "Whenever this creature or another creature you control dies, each opponent loses 1 life and you gain 1 life.",
            "{1}{B}", 2, 1, 1);
        RunScenario(defiant, BasicLand("Swamp", "B"), [], [cutthroat, Ornithopter], [], (game, caster) =>
        {
            AssertBoundary(caster, life, loss: 1);
            Assert.Equal(life == 1, game.Seats[0].Player.Board.Exists(p => p.Id == 2));
        });
    }

    /// <summary>Reserves life for the rival gain and drain triggered by The Seriema's entry search.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithSeriemaEntry_BudgetsArchivistAndPriest(int life)
    {
        var seriema = Read("The Seriema", "Legendary Artifact — Spacecraft",
            "When The Seriema enters, search your library for a legendary creature card, reveal it, put it into your hand, then shuffle.\n"
            + "Station", "{1}{W}{W}", 3) with
        { Search = null };
        var archivist = Read("Archivist of Oghma", "Creature — Halfling Cleric",
            "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2, 2, 2);
        var priest = Read("Marauding Blight-Priest", "Creature — Vampire Cleric",
            "Whenever you gain life, each opponent loses 1 life.", "{2}{B}", 3, 3, 2);
        RunScenario(seriema, BasicLand("Plains", "W"), [], [archivist, priest], [Sheoldred], (_, caster) =>
        {
            Assert.Contains(10, caster.Player.Library.ToArray());
            AssertBoundary(caster, life, loss: 1);
            Assert.Equal(life > 1, caster.Player.Hand.Contains(10));
        });
    }

    /// <summary>Counts only the original Cleric for Soul of the Harvest and forecasts the resulting life loss.</summary>
    [Fact]
    public void CastNext_WithStarscapeOffspring_CountsOnlyOneNontokenEntry()
    {
        var cleric = Read("Starscape Cleric", "Creature — Bat Cleric",
            "Offspring {2}{B} (You may pay an additional {2}{B} as you cast this spell. If you do, when this creature enters, "
            + "create a 1/1 token copy of it.)\nFlying\nThis creature can't block.\n"
            + "Whenever you gain life, each opponent loses 1 life.", "{1}{B}", 2, 2, 1);
        var soul = Read("Soul of the Harvest", "Creature — Elemental",
            "Trample\nWhenever another nontoken creature you control enters, you may draw a card.", "{4}{G}{G}", 6, 6, 6);
        RunScenario(cleric, BasicLand("Swamp", "B"), [soul], [Sheoldred], [], (_, caster) =>
        {
            caster.Life = 5;
            var player = caster.Player;
            int librarySize = player.Library.Length;
            int forecast = GoldfishCastForecast.LifeLoss(player, 1);

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(2, player.Board.Count(p => p.Card.Name == cleric.Name));
            Assert.Equal((double)forecast, 5 - caster.Life);
            Assert.Equal(3.0, caster.Life);
            Assert.Equal(librarySize - 1, player.Library.Length);
        });
    }

    private static void AssertBoundary(TableGame.Seat caster, int life, int loss, int spellId = 1)
    {
        var player = caster.Player;
        caster.Life = life;
        Assert.Contains(spellId, player.Hand);
        int casts = player.SpellsCastThisTurn;
        var result = player.Policy.CastNext();

        if (life == loss)
        {
            Assert.Equal(casts, player.SpellsCastThisTurn);
            Assert.Contains(spellId, player.Hand);
            Assert.Equal((double)life, caster.Life);
        }
        else
        {
            Assert.Equal(GoldfishCastResult.Progress, result);
            Assert.Equal(casts + 1, player.SpellsCastThisTurn);
            Assert.DoesNotContain(spellId, player.Hand);
            Assert.Equal(1.0, caster.Life);
        }

        Assert.Null(caster.Loss);
    }

    private static void RunScenario(GoldfishCard spell, GoldfishCard land, GoldfishCard[] ownBoard,
        GoldfishCard[] rivalBoard, GoldfishCard[] library, Action<TableGame, TableGame.Seat> verify)
    {
        const int landCount = 6;
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank],
            [spell, .. Enumerable.Repeat(land, landCount), .. ownBoard, .. Enumerable.Repeat(Blank, 2 - ownBoard.Length), .. library]);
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
            for (int i = 0; i < rivalBoard.Length; i++)
            {
                var rival = game.Seats[0].Player;
                rival.Hand.Remove(i + 1);
                rival.Resolve(i + 1);
            }

            for (int i = 0; i < ownBoard.Length; i++)
            {
                int id = landCount + 2 + i;
                int index = caster.Player.Library.IndexOf(id);
                if (index >= 0)
                {
                    caster.Player.SetAside(index);
                }

                caster.Player.Resolve(id);
            }

            verify(game, caster);
        });
        Assert.True(verified);
    }

    private static void PutInGraveyard(GoldfishPlayer player, int id)
    {
        int index = player.Library.IndexOf(id);
        Assert.True(index >= 0);
        player.SetAside(index);
        player.Hand.Add(id);
        player.DiscardCard(id);
    }
}
