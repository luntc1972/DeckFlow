using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.ChosenSweepLifeTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises sweep decisions whose life costs include resolving triggered abilities.</summary>
public sealed class ChainedLifeLossTests
{
    private const string Deluge = "Toxic Deluge";
    private const string Dreams = "Sickening Dreams";
    private const string Damnation = "Damnation";
    private const string Crux = "Crux of Fate";

    private static readonly GoldfishCard Emeritus = Read("Archmage Emeritus", "Creature — Human Wizard",
        "Magecraft — Whenever you cast or copy an instant or sorcery spell, draw a card.", "{2}{U}{U}", 4, 2, 2);
    internal static readonly GoldfishCard Sheoldred = Read("Sheoldred, the Apocalypse", "Legendary Creature — Phyrexian Praetor",
        "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life.",
        "{2}{B}{B}", 4, 4, 5);
    private static readonly GoldfishCard Cutthroat = Read("Zulaport Cutthroat", "Creature — Human Rogue Ally",
        "Whenever this creature or another creature you control dies, each opponent loses 1 life and you gain 1 life.",
        "{1}{B}", 2, 1, 1);

    private static readonly GoldfishCard CruxCard = Read(Crux, "Sorcery",
        "Choose one —\n• Destroy all Dragon creatures.\n• Destroy all non-Dragon creatures.", "{3}{B}{B}", 5);

    /// <summary>Budgets Sheoldred's drain from drawing on the cast and chooses the largest safe X when the sweep is required.</summary>
    [Theory]
    [InlineData(Deluge, 3, 0)]
    [InlineData(Deluge, 4, 0)]
    [InlineData(Deluge, 5, 0)]
    [InlineData(Deluge, 6, 3)]
    [InlineData(Deluge, 7, 4)]
    [InlineData(Dreams, 3, 0)]
    [InlineData(Dreams, 4, 0)]
    [InlineData(Dreams, 5, 2)]
    [InlineData(Dreams, 6, 3)]
    public void CastNext_WithMagecraftAndSheoldred_HoldsOrCastsSafely(string spell, int life, int requiredX)
    {
        RunTable([Sweep(spell), Swamp, Swamp, Swamp, Emeritus], 3, (game, caster) =>
        {
            caster.Player.Draw(3);
            caster.Player.Resolve(5);
            game.Seats[0].Player.Resolve(1);
            var victim = AddCreature(game.Seats[1], Read("Victim", "Creature", "", "{B}", 1, 5, 1));
            caster.Life = life;

            if (requiredX == 0)
            {
                AssertSafeSweep(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(victim, game.Seats[1].Player.Board);
            Assert.Equal(life - requiredX - 2, caster.Life);
        }, Sheoldred);
    }

    /// <summary>Counts both magecraft draws before spending a ritual to cast Toxic Deluge.</summary>
    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    public void CastNext_WithRitualAndTwoMagecraftDraws_SpendsOnlyWhenBothSpellsAreSafe(int life, bool mustCast)
    {
        RunTable([Sweep(Deluge), Swamp, Swamp, Ritual, Emeritus], 2, (game, caster) =>
        {
            caster.Player.Hand.Add(4);
            caster.Player.Resolve(5);
            game.Seats[0].Player.Resolve(1);
            var victim = AddCreature(game.Seats[1], Read("Victim", "Creature", "", "{2}{B}", 3, 5, 3));
            caster.Life = life;

            if (!mustCast)
            {
                AssertHeld(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(victim, game.Seats[1].Player.Board);
            Assert.DoesNotContain(4, caster.Player.Hand);
            Assert.Equal(2, caster.Player.SpellsCastThisTurn);
            Assert.Equal(1, caster.Life);
        }, Sheoldred);
    }

    /// <summary>Counts a caster's own triggered life loss after the magecraft draw.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CastNext_WithOwnDrawDrain_BudgetsTheChainedLoss(int life, bool mustCast)
    {
        var listener = Read("Draw listener", "Creature", "Whenever you draw a card, you lose 1 life.",
            "{B}", 1, 0, 5);
        Assert.Contains(listener.Effects, effect => effect is { Trigger: Trigger.CardDrawn, Kind: EffectKind.LifeLoss, Amount: 1 });
        RunTable([Sweep(Deluge), Swamp, Swamp, Swamp, Emeritus, listener], 3, (game, caster) =>
        {
            caster.Player.Resolve(5);
            caster.Player.Resolve(6);
            var victim = AddCreature(game.Seats[0], Read("Victim", "Creature", "", "{B}", 1, 5, 1));
            caster.Life = life;

            if (!mustCast)
            {
                AssertHeld(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(victim, game.Seats[0].Player.Board);
            Assert.Equal(1, caster.Life);
        });
    }

    /// <summary>Ignores Sheoldred on an eliminated seat when forecasting magecraft draws.</summary>
    [Fact]
    public void CastNext_WithEliminatedSheoldred_CastsFullDeluge()
    {
        RunTable([Sweep(Deluge), Swamp, Swamp, Swamp, Emeritus], 3, (game, caster) =>
        {
            caster.Player.Resolve(5);
            var eliminated = game.Seats[0];
            eliminated.Player.Resolve(1);
            eliminated.Life = 0;
            eliminated.Loss = new(TableLossCause.Combat, null, 0);
            var victim = AddCreature(game.Seats[1], Read("Victim", "Creature", "", "{3}{B}", 4, 5, 4));
            caster.Life = 5;

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(victim, game.Seats[1].Player.Board);
            Assert.Equal(1, caster.Life);
        }, Sheoldred);
    }

    /// <summary>Counts Cutthroat and both of its allies at the lethal and survivable sweep boundaries.</summary>
    [Theory]
    [InlineData(Damnation, 3, false)]
    [InlineData(Damnation, 4, true)]
    [InlineData(Crux, 3, false)]
    [InlineData(Crux, 4, true)]
    [InlineData(Deluge, 4, false)]
    [InlineData(Deluge, 5, true)]
    [InlineData(Dreams, 4, false)]
    [InlineData(Dreams, 5, true)]
    public void CastNext_WithThreeCutthroatDeaths_HoldsOrSweepsWithOneLifeLeft(string spell, int life, bool mustCast)
    {
        RunSpell(spell == Crux ? CruxCard : Sweep(spell), 3, (game, caster) =>
        {
            var rival = game.Seats[0];
            AddCreature(rival, Cutthroat);
            AddCreature(rival, Read("First ally", "Creature", "", "{B}", 1, 2, 1));
            AddCreature(rival, Read("Second ally", "Creature", "", "{B}", 1, 2, 1));
            caster.Life = life;

            if (!mustCast)
            {
                AssertHeld(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Empty(rival.Player.Board);
            Assert.Equal(1, caster.Life);
        });
    }

    /// <summary>Chooses X equal to two when killing the toughness-three ally would make either variable sweep lethal.</summary>
    [Theory]
    [InlineData(Deluge)]
    [InlineData(Dreams)]
    public void CastNext_WithLethalFullSweep_ChoosesSmallerX(string spell)
    {
        RunSpell(Sweep(spell), 3, (game, caster) =>
        {
            var rival = game.Seats[0];
            AddCreature(rival, Cutthroat);
            AddCreature(rival, Read("Small ally", "Creature", "", "{1}{B}", 2, 2, 2));
            var survivor = AddCreature(rival, Read("Large ally", "Creature", "", "{2}{B}", 3, 3, 3));
            caster.Life = 5;

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Same(survivor, Assert.Single(rival.Player.Board));
            Assert.Equal(1, caster.Life);
        });
    }

    /// <summary>Adds both rivals' simultaneous drains and excludes an indestructible creature from Damnation's victims.</summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void CastNext_WithTwoCutthroatsAndIndestructibleAlly_CountsOnlyActualDeaths(int life, bool mustCast)
    {
        RunSpell(Sweep(Damnation), 0, (game, caster) =>
        {
            var firstRival = game.Seats[0];
            var secondRival = game.Seats[1];
            foreach (var rival in new[] { firstRival, secondRival })
            {
                AddCreature(rival, Cutthroat);
                AddCreature(rival, Read("Ally", "Creature", "", "{B}", 1, 2, 1));
            }

            var survivor = AddCreature(firstRival, Read("Protected ally", "Creature", "", "{B}", 1, 2, 1));
            survivor.TemporaryIndestructible = true;
            caster.Life = life;

            if (!mustCast)
            {
                AssertHeld(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Same(survivor, Assert.Single(firstRival.Player.Board));
            Assert.Empty(secondRival.Player.Board);
            Assert.Equal(1, caster.Life);
        });
    }

    /// <summary>Counts an own death-triggered draw and life loss, including Sheoldred when present.</summary>
    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(false, 3, true)]
    [InlineData(true, 4, false)]
    [InlineData(true, 5, true)]
    public void CastNext_WithOwnDeathTrigger_BudgetsDrawAndLifeLoss(bool sheoldred, int life, bool mustCast)
    {
        var listener = Read("Death listener", "Creature",
            "Whenever another creature you control dies, you draw a card and you lose 1 life.",
            "{B}", 1, 0, 1);
        Assert.Contains(listener.Effects, effect => effect is { Trigger: Trigger.OtherCreatureDies, Kind: EffectKind.Draw, DrawLifeLoss: 1 });
        RunTable([Sweep(Deluge), Swamp, Swamp, Swamp, listener], 3, (game, caster) =>
        {
            caster.Player.Resolve(5);
            AddCreature(caster, Read("Own ally", "Creature", "", "{B}", 1, 1, 1));
            var rival = game.Seats[0];
            AddCreature(rival, Read("Rival ally", "Creature", "", "{1}{B}", 2, 2, 1));
            if (sheoldred)
            {
                rival.Player.Resolve(1);
            }

            caster.Life = life;
            if (!mustCast)
            {
                AssertHeld(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Single(caster.Player.Hand);
            Assert.Equal(1, caster.Life);
        }, sheoldred ? Sheoldred : null);
    }

    /// <summary>Chooses the worthwhile non-Dragon mode when killing the Dragons would drain the caster's last life.</summary>
    [Fact]
    public void CastNext_WithFatalDragonMode_ChoosesNonDragonMode()
    {
        RunSpell(CruxCard, 0, (game, caster) =>
        {
            var rival = game.Seats[0];
            var cutthroat = AddCreature(rival, Cutthroat);
            var dragon = Read("Dragon", "Creature — Dragon", "", "{3}{B}", 4, 4, 4);
            var first = AddCreature(rival, dragon);
            var second = AddCreature(rival, dragon);
            caster.Life = 2;

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(cutthroat, rival.Player.Board);
            Assert.Contains(first, rival.Player.Board);
            Assert.Contains(second, rival.Player.Board);
            Assert.Equal(1, caster.Life);
        });
    }

    /// <summary>Exiles or bounces Cutthroat without producing a creature-death drain.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_WithNonDeathSweepAtOneLife_RemovesCutthroatSafely(bool bounce)
    {
        var spell = bounce
            ? Read("Cyclonic Rift", "Instant", "Return target nonland permanent you don't control to its owner's hand.\nOverload {6}{U}", "{1}{U}", 2)
            : Read("Final Judgment", "Sorcery", "Exile all creatures.", "{4}{W}{W}", 6);
        var island = BasicLand("Island", "U");
        var plains = BasicLand("Plains", "W");
        RunTable([spell, island, plains, plains, Swamp, Swamp, Swamp, Swamp], 7, (game, caster) =>
        {
            var rival = game.Seats[0];
            rival.Player.Hand.Remove(1);
            rival.Player.Resolve(1);
            var second = AddCreature(game.Seats[1], Read("Other rival", "Creature", "", "{B}", 1, 2, 2));
            caster.Life = 1;

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Empty(rival.Player.Board);
            Assert.DoesNotContain(second, game.Seats[1].Player.Board);
            Assert.Equal(bounce, rival.Player.Hand.Contains(1));
            Assert.Equal(1, caster.Life);
        }, Cutthroat);
    }

    internal static GoldfishCard Read(string name, string type, string oracle, string? cost = null, int manaValue = 0,
        int power = 0, int toughness = 0) =>
        Profile(Card(name, type, oracle, cost, manaValue) with
        {
            Power = power.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Toughness = toughness.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }).Library[0];

    internal static GoldfishCard BasicLand(string name, string mana) =>
        Profile(Card(name, $"Basic Land — {name}", $"({{T}}: Add {{{mana}}}.)") with
        {
            ProducedMana = [mana],
        }).Library[0];

    private static void AssertSafeSweep(TableGame.Seat caster)
    {
        Action unchanged = CaptureResources(caster);
        int casts = caster.Player.SpellsCastThisTurn;
        caster.Player.Policy.CastNext();
        if (caster.SweepersCast == 0)
        {
            unchanged();
            Assert.Equal(casts, caster.Player.SpellsCastThisTurn);
        }
        else
        {
            Assert.True(caster.Life > 0);
        }
    }

    internal static void AssertHeld(TableGame.Seat caster)
    {
        Action unchanged = CaptureResources(caster);
        int sweeps = caster.SweepersCast;
        int casts = caster.Player.SpellsCastThisTurn;
        caster.Player.Policy.CastNext();
        unchanged();
        Assert.Equal(sweeps, caster.SweepersCast);
        Assert.Equal(casts, caster.Player.SpellsCastThisTurn);
    }
}
