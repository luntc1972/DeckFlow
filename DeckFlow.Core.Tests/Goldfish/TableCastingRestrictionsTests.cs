using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.ChosenSweepLifeTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;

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

    /// <summary>Keeps the ritual and its payoff in hand when the turn allows only one spell.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_RitualAndDrawSpell_RequiresTwoAllowedCasts(bool restricted)
    {
        GoldfishCard draw = Read("Draw spell", "Sorcery", "Draw two cards.", "{2}{B}", 3);
        RunTable([draw, Swamp, Ritual], 1, (game, caster) =>
        {
            if (restricted)
            {
                game.Seats[0].Player.Resolve(1);
            }

            GoldfishPlayer player = caster.Player;
            player.Hand.Add(3);
            player.Policy.CastNext();

            if (restricted)
            {
                Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
                Assert.Equal(0, player.SpellsCastThisTurn);
                Assert.False(Assert.Single(player.Board).Tapped);
            }
            else
            {
                Assert.Equal(2, player.SpellsCastThisTurn);
            }
        }, restricted ? Eidolon() : null);
    }

    /// <summary>Uses one ritual to fund a creature under a one-noncreature-spell rule.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_DeafeningSilenceWithCreaturePayoff_CastsOnlyDarkRitual(bool cabalFirst)
    {
        GoldfishCard creature = TableTestDecks.Creature("Creature payoff", 4) with
        {
            CastingCost = new Cost { Generic = 4 },
            ManaValue = 4,
        };
        GoldfishCard cabal = Read("Cabal Ritual", "Instant",
            "Add {B}{B}{B}.\nThreshold — Add {B}{B}{B}{B}{B} instead if seven or more cards are in your graveyard.",
            "{1}{B}", 2);
        RunTable([creature, Swamp, Swamp, Ritual, cabal], 2, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            GoldfishPlayer player = caster.Player;
            PrepareHand(player, cabalFirst ? [1, 5, 4] : [1, 4]);
            player.Policy.CastNext();

            Assert.Equal(4, Assert.Single(player.Graveyard));
            Assert.Contains(player.Board, permanent => permanent.Id == 1 && !permanent.Removed);
            Assert.Equal(cabalFirst ? new[] { 5 } : Array.Empty<int>(), player.Hand.ToArray());
        }, DeafeningSilence());
    }

    /// <summary>Attempts a hand combo only when the turn allows both of its pieces to be cast.</summary>
    [Theory]
    [InlineData("Eidolon of Rhetoric", false, false)]
    [InlineData(null, false, true)]
    [InlineData("Deafening Silence", true, true)]
    [InlineData("Deafening Silence", false, false)]
    public void CheckCombo_TwoPiecesInHand_OnlyWinsWhenBothCastsAreAllowed(
        string? restrictionName, bool creaturePiece, bool wins)
    {
        GoldfishCard? restriction = restrictionName switch
        {
            "Eidolon of Rhetoric" => Eidolon(),
            "Deafening Silence" => DeafeningSilence(),
            _ => null,
        };
        GoldfishCard first = Spell("First piece", 1) with { IsPermanent = true, Types = CardType.Artifact };
        GoldfishCard second = Spell("Second piece", 1) with
        {
            IsPermanent = true,
            Types = creaturePiece ? CardType.Creature : CardType.Artifact,
            IsCreature = creaturePiece,
            Power = creaturePiece ? 1 : 0,
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], restriction is null ? [] : [restriction]);
        decks[2] = Deck([Blank], [first, Swamp, Swamp, second], new GoldfishCombo([first.Name, second.Name]));
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });

        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            if (restriction is not null)
            {
                game.Seats[0].Player.Resolve(1);
            }

            GoldfishPlayer player = caster.Player;
            PrepareMana(player, 2);
            player.Hand.Add(4);
            player.Policy.CheckCombo();

            if (wins)
            {
                Assert.Same(caster, game.Winner);
                Assert.Equal(TableLossCause.Combo, game.WinCause);
            }
            else
            {
                Assert.Equal(new[] { 1, 4 }, player.Hand.ToArray());
                Assert.False(game.Finished);
                Assert.All(player.Board, permanent => Assert.False(permanent.Tapped));
            }
        });
    }

    /// <summary>Creates a profiled one-spell restriction.</summary>
    private static GoldfishCard Eidolon() => Read("Eidolon of Rhetoric", "Enchantment Creature — Spirit",
        "Each player can't cast more than one spell each turn.", "{2}{W}", 3);

    /// <summary>Creates a profiled one-noncreature-spell restriction.</summary>
    private static GoldfishCard DeafeningSilence() => Read("Deafening Silence", "Enchantment",
        "Each player can't cast more than one noncreature spell each turn.", "{W}", 1);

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
