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
    private static readonly GoldfishCard Culling = Read("Culling the Weak", "Instant",
        "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.", "{B}", 1);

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

    /// <summary>Culling can fund both combo pieces after sacrificing Eidolon.</summary>
    [Fact]
    public void CheckCombo_CullingLiftsOwnEidolon_WinsWithBothPieces()
    {
        var first = Read("First piece", "Artifact", "", "{B}", 1);
        var second = Read("Second piece", "Artifact", "", "{B}", 1);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [first, Swamp, second, Culling, Eidolon()],
            new GoldfishCombo([first.Name, second.Name]));
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });

        game.Run(default, caster =>
        {
            if (caster != game.Seats[2] || game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = caster.Player;
            PrepareMana(player, 1);
            player.Resolve(5);
            PrepareHand(player, 1, 3, 4);

            player.Policy.CheckCombo();

            Assert.Equal(1, player.SpellsCastThisTurn);

            player.Policy.CheckCombo();

            Assert.Same(caster, game.Winner);
            Assert.Equal(TableLossCause.Combo, game.WinCause);
            Assert.Equal(3, player.SpellsCastThisTurn);
            Assert.Empty(player.Hand);
            Assert.Equal(new[] { 1, 2, 3 },
                player.Board.Where(permanent => !permanent.Removed).Select(permanent => permanent.Id).OrderBy(id => id));
            Assert.True(Assert.Single(player.Board, permanent => permanent.Id == 2).Tapped);
        });
    }

    /// <summary>Culling removes its controller's casting restriction before the payoff is cast.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CullingSacrificesOwnCastingRestriction_CastsBothSpells(bool canonist)
    {
        RunTable([RitualPayoff(), Swamp, Culling, canonist ? Canonist() : Eidolon()], 1, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Resolve(4);
            PrepareHand(player, 1, 3);

            player.Policy.CastNext();

            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Empty(player.Hand);
            Assert.DoesNotContain(player.Board, permanent => permanent.Id == 4 && !permanent.Removed);
            Assert.Contains(player.Board, permanent => permanent.Id == 1 && !permanent.Removed);
        });
    }

    /// <summary>Sacrificing a creature cannot remove a casting restriction controlled by a rival.</summary>
    [Fact]
    public void CastNext_CullingUnderRivalEidolon_KeepsVictimAndMana()
    {
        var victim = TableTestDecks.Creature("Victim", 1);
        RunTable([RitualPayoff(), Swamp, Culling, victim], 1, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            GoldfishPlayer player = caster.Player;
            player.Resolve(4);
            PrepareHand(player, 1, 3);

            player.Policy.CastNext();

            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
            Assert.Contains(player.Board, permanent => permanent.Id == 4 && !permanent.Removed);
            Assert.False(Assert.Single(player.Board, permanent => permanent.Id == 2).Tapped);
        }, Eidolon());
    }

    /// <summary>Urza spends mana and removes a library card only when the free creature cast is allowed.</summary>
    [Theory]
    [InlineData("Drannith Magistrate", false, false)]
    [InlineData("Eidolon of Rhetoric", true, false)]
    [InlineData(null, false, true)]
    [InlineData("Deafening Silence", true, true)]
    public void ActivateDoctor_UrzaFacingCastingRestrictions_PaysOnlyForAllowedCast(
        string? restrictionName, bool alreadyCast, bool activates)
    {
        GoldfishCard? restriction = restrictionName switch
        {
            "Drannith Magistrate" => Read("Drannith Magistrate", "Creature — Human Wizard",
                "Your opponents can't cast spells from anywhere other than their hands.", "{1}{W}", 2),
            "Eidolon of Rhetoric" => Eidolon(),
            "Deafening Silence" => DeafeningSilence(),
            _ => null,
        };
        var urza = Read("Urza, Lord High Artificer", "Legendary Creature — Human Artificer",
            "{5}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.",
            "{2}{U}{U}", 4);
        RunTable([FirstInstant, Swamp, Swamp, Swamp, Swamp, Swamp, urza,
            .. Enumerable.Repeat(RitualPayoff(), 53)], 5, (game, caster) =>
        {
            if (restriction is not null)
            {
                game.Seats[0].Player.Resolve(1);
            }

            GoldfishPlayer player = caster.Player;
            player.Resolve(7);
            if (alreadyCast)
            {
                Assert.True(player.Cast(1, free: true));
                Assert.Equal(1, player.NoncreatureSpellsCastThisTurn);
            }

            Assert.Equal(5, player.Mana.Available);
            int librarySize = player.Library.Length;
            int spellsCast = player.SpellsCastThisTurn;
            player.ActivateDoctor();

            Assert.Equal(activates ? 0 : 5, player.Mana.Available);
            Assert.Equal(librarySize - (activates ? 1 : 0), player.Library.Length);
            Assert.Equal(spellsCast + (activates ? 1 : 0), player.SpellsCastThisTurn);
            Assert.All(player.Board.Where(permanent => permanent.Land),
                permanent => Assert.Equal(activates, permanent.Tapped));
            if (activates)
            {
                Assert.Contains(player.Board, permanent => permanent.Id >= 8 && permanent.Creature && !permanent.Removed);
            }
        }, restriction);
    }

    /// <summary>Culling can fund Diabolic Intent only when each spell has a creature to sacrifice.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CullingFundsDiabolicIntent_RequiresTwoVictims(bool hasSecondVictim)
    {
        var intent = Read("Diabolic Intent", "Sorcery", "As an additional cost to cast this spell, sacrifice a creature.\n"
            + "Search your library for a card, put that card into your hand, then shuffle.", "{1}{B}", 2);
        var victim = TableTestDecks.Creature("Victim", 1);
        RunTable([intent, Swamp, Culling, victim, victim, .. Enumerable.Repeat(RitualPayoff(), 4)], 1, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Resolve(4);
            if (hasSecondVictim)
            {
                player.Resolve(5);
            }
            PrepareHand(player, 1, 3);

            player.Policy.CastNext();

            Assert.Equal(hasSecondVictim ? 2 : 0, player.SpellsCastThisTurn);
            Assert.Equal(hasSecondVictim, Assert.Single(player.Board, permanent => permanent.Id == 2).Tapped);
            if (hasSecondVictim)
            {
                Assert.DoesNotContain(1, player.Hand);
                Assert.DoesNotContain(3, player.Hand);
                Assert.DoesNotContain(player.Board, permanent => permanent.Creature && !permanent.Removed);
            }
            else
            {
                Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
                Assert.Contains(player.Board, permanent => permanent.Id == 4 && !permanent.Removed);
            }
        });
    }

    /// <summary>Culling's victim leaves a Spirit for Diabolic Intent to sacrifice.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CullingVictimLeavesToken_CastsDiabolicIntentToo(bool eidolonInRivalDeck)
    {
        var intent = Read("Diabolic Intent", "Sorcery", "As an additional cost to cast this spell, sacrifice a creature.\n"
            + "Search your library for a card, put that card into your hand, then shuffle.", "{1}{B}", 2);
        var oligarch = Read("Imperious Oligarch", "Creature — Human Cleric",
            "Vigilance\nAfterlife 1 (When this creature dies, create a 1/1 white and black Spirit creature token with flying.)",
            "{W}{B}", 2) with
        {
            Power = 2,
            Toughness = 1
        };
        var tutorTarget = RitualPayoff();
        RunTable([intent, Swamp, Culling, oligarch, .. Enumerable.Repeat(tutorTarget, 5)], 1, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Resolve(4);
            PrepareHand(player, 1, 3);

            player.Policy.CastNext();

            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(tutorTarget.Name, player.Card(Assert.Single(player.Hand)).Name);
            var swamp = Assert.Single(player.Board, permanent => !permanent.Removed);
            Assert.Equal(2, swamp.Id);
            Assert.True(swamp.Tapped);
        }, eidolonInRivalDeck ? Eidolon() : null);
    }

    /// <summary>Only creature tokens from a death listener can pay Diabolic Intent's sacrifice cost.</summary>
    [Theory]
    [InlineData("1/1 black Zombie creature", EffectKind.Tokens, 2)]
    [InlineData("Treasure", EffectKind.Treasure, 0)]
    public void CastNext_CullingDeathListener_RequiresCreatureTokenForDiabolicIntent(
        string token, EffectKind expectedKind, int expectedCasts)
    {
        var intent = Read("Diabolic Intent", "Sorcery", "As an additional cost to cast this spell, sacrifice a creature.\n"
            + "Search your library for a card, put that card into your hand, then shuffle.", "{1}{B}", 2);
        var victim = TableTestDecks.Creature("Plain victim", 1);
        var listener = Read("Death listener", "Enchantment",
            $"Whenever a creature you control dies, create a {token} token.", "{B}", 1);
        Assert.Contains(listener.Effects, effect => effect.Kind == expectedKind && effect.Trigger == Trigger.CreatureDies);

        RunTable([intent, Swamp, Culling, victim, listener, .. Enumerable.Repeat(RitualPayoff(), 5)], 1, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Resolve(4);
            player.Resolve(5);
            PrepareHand(player, 1, 3);

            player.Policy.CastNext();

            Assert.Equal(expectedCasts, player.SpellsCastThisTurn);
        });
    }

    /// <summary>Culling removes Eidolon so Dark Ritual and the payoff can follow.</summary>
    [Fact]
    public void CastNext_CullingAndDarkRitualUnderOwnEidolon_CastsCullingFirst()
    {
        var payoff = RitualPayoff() with
        {
            CastingCost = new Cost { Generic = 6 },
            ManaValue = 6,
        };
        RunTable([payoff, Swamp, Ritual, Culling, Eidolon()], 1, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Resolve(5);
            PrepareHand(player, 1, 3, 4);

            player.Policy.CastNext();

            Assert.Equal(3, player.SpellsCastThisTurn);
            Assert.Empty(player.Hand);
            var swamp = Assert.Single(player.Board, permanent => permanent.Id == 2 && !permanent.Removed);
            Assert.True(swamp.Tapped);
            Assert.DoesNotContain(player.Board, permanent => permanent.Id == 5 && !permanent.Removed);
            Assert.Single(player.Board, permanent => permanent.Id == 1 && !permanent.Removed);
        });
    }

    /// <summary>Canonist permits an artifact payoff after a ritual and blocks a nonartifact payoff.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_RitualUnderCanonist_CastsOnlyWithArtifactPayoff(bool artifactPayoff)
    {
        GoldfishCard payoff = RitualPayoff() with { CastingCost = new Cost { Generic = 3 }, ManaValue = 3 };
        if (artifactPayoff)
        {
            payoff = payoff with { Types = CardType.Artifact | CardType.Creature };
        }

        RunTable([payoff, Swamp, Ritual], 1, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            GoldfishPlayer player = caster.Player;
            PrepareHand(player, 1, 3);

            player.Policy.CastNext();

            Assert.Equal(artifactPayoff ? 2 : 0, player.SpellsCastThisTurn);
            Assert.Equal(artifactPayoff, Assert.Single(player.Board, permanent => permanent.Id == 2).Tapped);
            if (artifactPayoff)
            {
                Assert.Empty(player.Hand);
                Assert.Contains(player.Board, permanent => permanent.Id == 1 && !permanent.Removed);
            }
            else
            {
                Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
            }
        }, Canonist());
    }

    /// <summary>A combo with one piece in play needs permission to cast both the ritual and the other piece.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckCombo_BoardPieceWithRitualFundedHandPiece_RequiresTwoAllowedCasts(bool restricted)
    {
        var first = Spell("First piece", 1) with { IsPermanent = true, Types = CardType.Artifact };
        var second = Spell("Second piece", 3) with { IsPermanent = true, Types = CardType.Artifact };
        var decks = TableTestDecks.Create();
        if (restricted)
        {
            decks[0] = Deck([Blank], [Eidolon()]);
        }
        decks[2] = Deck([Blank], [second, Swamp, Ritual, first], new GoldfishCombo([first.Name, second.Name]));
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });

        game.Run(default, caster =>
        {
            if (caster != game.Seats[2] || game.Turn != 1)
            {
                return;
            }

            if (restricted)
            {
                game.Seats[0].Player.Resolve(1);
            }
            GoldfishPlayer player = caster.Player;
            PrepareMana(player, 1);
            player.Resolve(4);
            player.Hand.Add(3);

            player.Policy.CheckCombo();

            if (restricted)
            {
                Assert.False(game.Finished);
                Assert.Equal(0, player.SpellsCastThisTurn);
                Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
                Assert.False(Assert.Single(player.Board, permanent => permanent.Id == 2).Tapped);
            }
            else
            {
                player.Policy.CheckCombo();

                Assert.Same(caster, game.Winner);
                Assert.Equal(TableLossCause.Combo, game.WinCause);
                Assert.Equal(2, player.SpellsCastThisTurn);
            }
        });
    }

    /// <summary>Spends a spare card on combo mana only when both pieces may be cast.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckCombo_SkirgeMana_OnlyDiscardsWhenBothCastsAreAllowed(bool restricted)
    {
        var first = Spell("First piece", 1) with { IsPermanent = true, Types = CardType.Artifact };
        var second = Spell("Second piece", 1) with { IsPermanent = true, Types = CardType.Artifact };
        var skirge = Read("Skirge Familiar", "Creature", "Flying\nDiscard a card: Add {B}.", "{4}{B}", 5);
        var decks = TableTestDecks.Create();
        if (restricted)
        {
            decks[0] = Deck([Blank], [Eidolon()]);
        }
        decks[2] = Deck([Blank], [first, Swamp, second, skirge, Blank], new GoldfishCombo([first.Name, second.Name]));
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });

        game.Run(default, caster =>
        {
            if (caster != game.Seats[2] || game.Turn != 1)
            {
                return;
            }

            if (restricted)
            {
                game.Seats[0].Player.Resolve(1);
            }

            GoldfishPlayer player = caster.Player;
            PrepareMana(player, 1);
            player.Resolve(4);
            player.Hand.AddRange([3, 5]);
            Assert.Equal(1, player.Mana.Available);

            player.Policy.CheckCombo();

            Assert.Equal(restricted ? new[] { 1, 3, 5 } : new[] { 1, 3 }, player.Hand.ToArray());
            Assert.Equal(restricted ? 1 : 2, player.Mana.Available);
            Assert.False(Assert.Single(player.Board, permanent => permanent.Id == 2).Tapped);
            Assert.Equal(0, player.SpellsCastThisTurn);
        });
    }

    /// <summary>Creates a four-mana creature that requires a ritual in the one-land fixture.</summary>
    private static GoldfishCard RitualPayoff() => TableTestDecks.Creature("Creature payoff", 4) with
    {
        CastingCost = new Cost { Generic = 4 },
        ManaValue = 4,
    };

    /// <summary>Creates a profiled one-nonartifact-spell restriction.</summary>
    private static GoldfishCard Canonist() => Read("Ethersworn Canonist", "Artifact Creature — Human Cleric",
        "Each player who has cast a nonartifact spell this turn can't cast additional nonartifact spells.", "{1}{W}", 2);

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
