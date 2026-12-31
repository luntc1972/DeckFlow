using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ChosenSweepLifeTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Requires every supported casting path to reserve life for the consequences of the cast.</summary>
public sealed class CastLifeBudgetTests
{
    internal static readonly GoldfishCard Blessing = Read("Treacherous Blessing", "Enchantment",
        "When this enchantment enters, draw three cards.\nWhenever you cast a spell, you lose 1 life.\n"
        + "When this enchantment becomes the target of a spell or ability, sacrifice it.", "{2}{B}", 3);

    private static readonly GoldfishCard Creature = Read("Creature with a draw", "Creature",
        "When this creature enters, draw a card.", "{1}{B}", 2, 1, 1);
    private static readonly GoldfishCard Artifact = Profile(Card("Sol Ring", "Artifact", "{T}: Add {C}{C}.", "{1}", 1) with
        {
            ProducedMana = ["C"],
        }).Library[0];
    private static readonly GoldfishCard DrawSpell = Read("Two-card draw", "Sorcery",
        "Draw two cards.", "{B}{B}", 2);
    private static readonly GoldfishCard FundedSpell = Read("Ritual-funded draw", "Sorcery",
        "Draw three cards.", "{3}{B}", 4);
    private static readonly GoldfishCard Island = BasicLand("Island", "U");
    private static readonly GoldfishCard Counter = Read("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2);
    private static readonly GoldfishScript Script = new()
    {
        KeepDeckOrder = true,
        KeepOpeningHand = true,
        RivalAnswers = [[], [], []],
    };

    /// <summary>Holds creature, artifact, draw, and ritual-funded spells when the Blessing's cast trigger is lethal.</summary>
    [Theory]
    [InlineData("solo", "creature")]
    [InlineData("solo", "artifact")]
    [InlineData("solo", "draw")]
    [InlineData("solo", "ritual")]
    [InlineData("bracket", "creature")]
    [InlineData("bracket", "artifact")]
    [InlineData("bracket", "draw")]
    [InlineData("bracket", "ritual")]
    [InlineData("table", "creature")]
    [InlineData("table", "artifact")]
    [InlineData("table", "draw")]
    [InlineData("table", "ritual")]
    public void CastNext_WithBlessingAtOneLife_LeavesAllResourcesUnchanged(string mode, string spellKind)
    {
        RunCast(mode, SpellOfKind(spellKind), blessed: true, ritual: spellKind == "ritual", player =>
        {
            SetLife(player, 1);
            AssertUnspent(player, () => player.Policy.CastNext());
        });
    }

    /// <summary>Spends enough life for a single spell, then holds the next available spell at one life.</summary>
    [Theory]
    [InlineData("solo", "creature")]
    [InlineData("solo", "artifact")]
    [InlineData("solo", "draw")]
    [InlineData("bracket", "creature")]
    [InlineData("bracket", "artifact")]
    [InlineData("bracket", "draw")]
    [InlineData("table", "creature")]
    [InlineData("table", "artifact")]
    [InlineData("table", "draw")]
    public void CastNext_WithBlessingAndTwoSpells_CastsExactlyOneAtTwoLife(string mode, string spellKind)
    {
        var spell = SpellOfKind(spellKind);
        RunCast(mode, spell, blessed: true, ritual: false, player =>
        {
            player.Hand.Add(5);
            SetLife(player, 2);

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(1, player.Driver.Life);
            AssertUnspent(player, () => player.Policy.CastNext());
            Assert.Single(player.Hand, id => id is 1 or 5);
        }, spell);
    }

    /// <summary>Needs one life for each of the ritual and the spell it funds.</summary>
    [Theory]
    [InlineData("solo", 2)]
    [InlineData("solo", 3)]
    [InlineData("bracket", 2)]
    [InlineData("bracket", 3)]
    [InlineData("table", 2)]
    [InlineData("table", 3)]
    public void CastNext_WithBlessingAndRequiredRitual_BudgetsBothCasts(string mode, int life)
    {
        RunCast(mode, FundedSpell, blessed: true, ritual: true, player =>
        {
            SetLife(player, life);
            if (life == 2)
            {
                AssertUnspent(player, () => player.Policy.CastNext());
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.DoesNotContain(5, player.Hand);
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(1, player.Driver.Life);
        });
    }

    /// <summary>Holds only the noncreature spell at Kambal's two-life boundary.</summary>
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, true)]
    [InlineData(3, false, true)]
    public void CastNext_WithRivalKambal_BudgetsOnlyNoncreatureDrain(int life, bool creature, bool mustCast)
    {
        var kambal = Read("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
            "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.",
            "{1}{W}{B}", 3, 2, 3);
        RunSpell(creature ? Creature : DrawSpell, 0, (game, caster) =>
        {
            ResolveKambal(game.Seats[0].Player);
            caster.Life = life;
            if (!mustCast)
            {
                AssertHeld(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(1, caster.Player.Hand);
            Assert.Equal(creature ? life : life - 2, caster.Life);
        }, kambal);
    }

    /// <summary>Adds the cast trigger to Phyrexian payment or the spell's own life loss.</summary>
    [Theory]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    public void CastNext_WithBlessingAndExistingLifeCost_BudgetsBothLosses(bool phyrexian, int life)
    {
        var spell = phyrexian
            ? Read("Gitaxian Probe", "Sorcery", "Look at target player's hand.\nDraw a card.", "{U/P}", 1)
            : Read("Night's Whisper", "Sorcery", "You draw two cards and you lose 2 life.", "{1}{B}", 2);
        RunCast("table", spell, blessed: true, ritual: false, player =>
        {
            SetLife(player, life);
            if (life == 3)
            {
                AssertUnspent(player, () => player.Policy.CastNext());
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(1, player.SpellsCastThisTurn);
            Assert.Equal(1, player.Driver.Life);
        });
    }

    /// <summary>Accounts for all three modeled draws when an opponent controls Sheoldred.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void CastNext_WithThreeDrawsAndSheoldred_HoldsOrSurvivesAtOneLife(int life)
    {
        var concentrate = Read("Concentrate", "Sorcery", "Draw three cards.", "{2}{U}{U}", 4);
        RunSpell(concentrate, 0, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            caster.Life = life;
            if (life == 6)
            {
                AssertHeld(caster);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Equal(3, caster.Player.Hand.Count);
            Assert.Equal(1, caster.Life);
        }, Sheoldred);
    }

    /// <summary>Applies the same cast-trigger reserve to a spell from the command zone.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithBlessingAndCommanderInCommandZone_HoldsOrCastsSafely(int life)
    {
        var commander = Read("Commander with a draw", "Legendary Creature",
            "When this creature enters, draw a card.",
            "{B}{B}{B}", 3, 2, 3);
        var game = OpenGame([commander], [Swamp, Swamp, Swamp, Blessing]);
        var player = game.Player!;
        player.Resolve(4);
        player.Hand.Clear();
        foreach (int id in new[] { 1, 2, 3 })
        {
            player.EnterLand(id);
        }

        game.Life = life;
        if (life == 1)
        {
            AssertUnspent(player, () => player.Policy.CastNext());
            Assert.False(player.CommanderInPlay[0]);
            return;
        }

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.True(player.CommanderInPlay[0]);
        Assert.True(game.Life > 0);
    }

    /// <summary>Uses Warp's legal one-mana deployment only when the cast trigger is survivable.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Warp_WithBlessingAndStationOpportunity_BudgetsTheCastTrigger(int life)
    {
        var loadingZone = Read("Loading Zone", "Enchantment",
            "If one or more counters would be put on a creature, Spacecraft, or Planet you control, twice that many of each of those kinds of counters are put on it instead.\nWarp {G}",
            "{3}{G}", 4);
        var forest = BasicLand("Forest", "G");
        var ship = Read("Spacecraft", "Artifact — Spacecraft", "Station\n4+ | Creatures you control get +3/+3.", "{2}", 2);
        var crew = TableTestDecks.Creature("Crew", 2);
        var game = OpenGame([Blank], [loadingZone, forest, ship, Blessing, crew]);
        var player = game.Player!;
        player.EnterLand(2);
        player.Resolve(3);
        player.Resolve(4);
        player.Resolve(5);
        player.Hand.Clear();
        player.Hand.Add(1);
        game.Life = life;

        if (life == 1)
        {
            AssertUnspent(player, () => Assert.Null(player.Policy.Warp()));
            return;
        }

        Assert.Equal(1, Assert.IsType<GoldfishPlayer.Permanent>(player.Policy.Warp()).Id);
        Assert.Equal(1, game.Life);
    }

    /// <summary>Declines a lethal free cast from discover and puts the discovered spell in hand.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Discover_WithBlessingAndFreeSpell_DeclinesOnlyTheLethalCast(int life)
    {
        var discovery = Read("U.S.S. Discovery, at Black Alert", "Legendary Artifact — Spacecraft",
            "Whenever U.S.S. Discovery enters or attacks, discover 5.\nStation\n6+ | Flying", "{3}{G}{G}", 5);
        var game = OpenGame([discovery], [Blessing, .. Enumerable.Repeat(Swamp, 9), DrawSpell]);
        var player = game.Player!;
        player.Resolve(1);
        player.Hand.Clear();
        game.Life = life;
        Assert.Equal(11, player.TopCard);

        player.Resolve(0);

        Assert.Equal(life == 1, player.Hand.Contains(11));
        Assert.Equal(life - 1, player.SpellsCastThisTurn);
        Assert.Equal(1, game.Life);
    }

    /// <summary>Budgets the cast of an uncounterable last combo piece before paying for it.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithBlessingAndProtectedComboFinish_BudgetsTheLastPiece(int life)
    {
        var horror = Read("Hullbreaker Horror", "Creature — Kraken Horror",
            "Flash\nThis spell can't be countered.\nWhenever you cast a spell, choose up to one —\n"
            + "• Return target spell you don't control to its owner's hand.\n• Return target nonland permanent to its owner's hand.",
            "{5}{U}{U}", 7, 7, 8);
        var vault = Read("Mana Vault", "Artifact", "{T}: Add {C}{C}{C}.", "{1}", 1);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [horror, Island, Island, Swamp, Swamp, Swamp, Swamp, Swamp, Artifact, vault, Blessing],
            new GoldfishCombo([horror.Name, Artifact.Name, vault.Name]));
        decks[0] = Deck([Blank], [Counter, Island, Island]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], Script);
        bool checkedCast = false;
        game.Run(default, caster =>
        {
            if (caster != game.Seats[2] || game.Turn != 1 || checkedCast)
            {
                return;
            }

            checkedCast = true;
            var rival = game.Seats[0];
            PrepareMana(rival.Player, 2);
            PrepareMana(caster.Player, 7);
            caster.Player.Resolve(9, entersTapped: true);
            caster.Player.Resolve(10, entersTapped: true);
            caster.Player.Resolve(11);
            caster.Player.Hand.Clear();
            caster.Player.Hand.Add(1);
            caster.Life = life;

            if (life == 1)
            {
                AssertHeld(caster);
                Assert.Null(game.Winner);
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Same(caster, game.Winner);
            Assert.Contains(1, rival.Player.Hand);
            Assert.Equal(1, caster.Life);
        });
        Assert.True(checkedCast);
    }

    /// <summary>Checks the funded cast before spending a discard on Skirge Familiar.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithBlessingAndDiscardMana_ForecastsBeforeDiscarding(int life)
    {
        var skirge = Read("Skirge Familiar", "Creature — Phyrexian Imp",
            "Flying\nDiscard a card: Add {B}.", "{4}{B}", 5, 3, 2);
        var game = OpenGame([Blank], [Creature, Swamp, skirge, Blessing, Swamp]);
        var player = game.Player!;
        player.EnterLand(2);
        player.Resolve(3);
        player.Resolve(4);
        player.Hand.Clear();
        player.Hand.AddRange([1, 5]);
        game.Life = life;

        if (life == 1)
        {
            AssertUnspent(player, () => player.Policy.CastNext());
            return;
        }

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Equal(1, Assert.Single(player.Hand));
        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Contains(player.Board, permanent => permanent.Id == 1);
        Assert.Equal(1, game.Life);
    }

    /// <summary>Holds a lethal answer and casts the same answer one life above the threshold.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Protect_WithBlessingAndCounterspell_HoldsOrAnswersSafely(int life)
    {
        var game = OpenGame([Blank], [Counter, Island, Island, Blessing], PodProfile.ForBracket(3));
        var player = game.Player!;
        player.Resolve(4);
        PrepareMana(player, 2);
        game.Life = life;

        if (life == 1)
        {
            AssertUnspent(player, () => Assert.False(player.Protect(Answer.Counterspell)));
            return;
        }

        Assert.True(player.Protect(Answer.Counterspell));
        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(1, player.SpellsCastThisTurn);
        Assert.Equal(1, game.Life);
    }

    /// <summary>Preserves the existing spell choice at one life without a listener and at high life with Blessing.</summary>
    [Theory]
    [InlineData("solo")]
    [InlineData("bracket")]
    [InlineData("table")]
    public void CastNext_WithoutLethalCastDrain_PreservesTheOrdinaryChoice(string mode)
    {
        int choice = 0;
        RunCast(mode, Creature, blessed: false, ritual: false, player =>
        {
            player.Hand.Add(5);
            SetLife(player, 1);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            choice = Assert.Single(new[] { 1, 5 }, id => !player.Hand.Contains(id));
            Assert.Equal(1, player.Driver.Life);
        }, Artifact);

        RunCast(mode, Creature, blessed: true, ritual: false, player =>
        {
            player.Hand.Add(5);
            SetLife(player, 20);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(choice, Assert.Single(new[] { 1, 5 }, id => !player.Hand.Contains(id)));
            Assert.Equal(19, player.Driver.Life);
        }, Artifact);
    }

    /// <summary>Forecasts a possible Ral loss without calling the scripted coin flip or advancing the policy RNG.</summary>
    [Fact]
    public void CastLifeLoss_WithRalCoinFlip_DoesNotConsumeRandomness()
    {
        var ral = Profile(new ScryfallCardData
        {
            Name = "Ral, Monsoon Mage // Ral, Leyline Prodigy",
            Cmc = 2,
            TypeLine = "Legendary Creature // Legendary Planeswalker",
            Layout = "transform",
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Ral, Monsoon Mage", TypeLine = "Legendary Creature — Human Wizard",
                    ManaCost = "{1}{R}", Power = "1", Toughness = "3",
                    OracleText = "Whenever you cast an instant or sorcery spell during your turn, flip a coin. If you lose the flip, Ral deals 1 damage to you. "
                        + "If you win the flip, you may exile Ral. If you do, return him to the battlefield transformed under his owner's control.",
                },
                new ScryfallFaceData
                {
                    Name = "Ral, Leyline Prodigy", TypeLine = "Legendary Planeswalker — Ral", Loyalty = "2",
                    OracleText = "Ral enters with an additional loyalty counter on him for each instant and sorcery spell you've cast this turn.",
                },
            ],
        }).Library[0];
        int flips = 0;
        var script = Script with
        {
            CoinFlip = () =>
            {
                flips++;
                return false;
            },
        };
        var deck = Deck([Blank], [DrawSpell, ral]);
        var control = new GoldfishGame(deck, null, 7, 0, null, script);
        var forecast = new GoldfishGame(deck, null, 7, 0, null, script);
        foreach (var game in new[] { control, forecast })
        {
            game.Player!.Open();
            game.Player!.Resolve(2);
            game.Player!.StartOwnTurn();
        }

        Assert.Equal(1, TableChosenSweep.CastLifeLoss(forecast.Player!, DrawSpell, earlierRituals: 0));
        Assert.Equal(control.Player!.PolicyRandom.NextDouble(), forecast.Player!.PolicyRandom.NextDouble());
        Assert.Equal(0, flips);
    }

    private static GoldfishCard SpellOfKind(string spellKind) => spellKind switch
    {
        "creature" => Creature,
        "artifact" => Artifact,
        "draw" => DrawSpell,
        "ritual" => FundedSpell,
        _ => throw new ArgumentOutOfRangeException(nameof(spellKind)),
    };

    private static GoldfishGame OpenGame(GoldfishCard[] commanders, GoldfishCard[] opening, PodProfile? profile = null)
    {
        var game = new GoldfishGame(Deck(commanders, opening), profile, 7, 0, null, Script);
        game.Player!.Open();
        return game;
    }

    private static void RunCast(string mode, GoldfishCard spell, bool blessed, bool ritual,
        Action<GoldfishPlayer> verify, GoldfishCard? extra = null)
    {
        GoldfishCard[] opening = [spell, Swamp, Swamp, Blessing, extra ?? Ritual];
        void Check(GoldfishPlayer player)
        {
            if (blessed)
            {
                player.Resolve(4);
            }

            player.Hand.Clear();
            player.Hand.Add(1);
            if (ritual)
            {
                player.Hand.Add(5);
            }

            verify(player);
        }

        if (mode == "table")
        {
            RunTable(opening, 2, (_, caster) => Check(caster.Player));
            return;
        }

        var game = OpenGame([Blank], opening, mode == "bracket" ? PodProfile.ForBracket(3) : null);
        PrepareMana(game.Player!, 2);
        Check(game.Player!);
    }

    private static void SetLife(GoldfishPlayer player, int life)
    {
        if (player.Driver is TableGame.Seat table)
        {
            table.Life = life;
        }
        else
        {
            ((GoldfishGame)player.Driver).Life = life;
        }
    }

    private static void AssertUnspent(GoldfishPlayer player, Action cast)
    {
        var hand = player.Hand.ToArray();
        var graveyard = player.Graveyard.ToArray();
        var board = player.Board.Select(permanent => (permanent, permanent.Tapped)).ToArray();
        var mana = player.Mana.Available;
        var life = player.Driver.Life;
        int spellsCast = player.SpellsCastThisTurn;

        cast();

        Assert.Equal(hand, player.Hand.ToArray());
        Assert.Equal(graveyard, player.Graveyard.ToArray());
        Assert.Equal(board, player.Board.Select(permanent => (permanent, permanent.Tapped)).ToArray());
        Assert.Equal(mana, player.Mana.Available);
        Assert.Equal(life, player.Driver.Life);
        Assert.Equal(spellsCast, player.SpellsCastThisTurn);
    }
}
