using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks target selection, fallback modes and answer retention for modal removal.</summary>
public sealed class TableModalRemovalTests
{
    private const string Hope = "Light of Hope";
    private const string Flame = "Flame of Anor";
    private const string Charm = "Izzet Charm";
    private const string Terminate = "Terminate";

    /// <summary>Checks that a legal target selects removal without a second beneficial mode.</summary>
    [Theory]
    [InlineData(false, Hope, CardType.Enchantment, 0)]
    [InlineData(true, Hope, CardType.Enchantment, 0)]
    [InlineData(false, Flame, CardType.Artifact, 0)]
    [InlineData(true, Flame, CardType.Artifact, 0)]
    [InlineData(false, Flame, CardType.Creature, 5)]
    [InlineData(true, Flame, CardType.Creature, 5)]
    [InlineData(false, Charm, CardType.Creature, 2)]
    [InlineData(true, Charm, CardType.Creature, 2)]
    [InlineData(false, Terminate, CardType.Creature, 8)]
    [InlineData(true, Terminate, CardType.Creature, 8)]
    public void CastNext_WithLegalRemovalTarget_UsesOnlyRemoval(bool stack, string name, CardType type, int toughness)
    {
        RunSpell(stack, Interaction(name), 0, (game, caster) =>
        {
            caster.Life = 10;
            var target = Add(game.Seats[0].Player, Target(type, toughness));
            int librarySize = caster.Player.Library.Length;

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.True(target.Removed);
            Assert.Equal(10, caster.Life);
            Assert.Empty(caster.Player.Hand);
            Assert.Equal(librarySize, caster.Player.Library.Length);
        });
    }

    /// <summary>Checks that Flame draws and Light gains life only at or below ten life.</summary>
    [Theory]
    [InlineData(false, Flame, 40, 2, 0)]
    [InlineData(true, Flame, 40, 2, 0)]
    [InlineData(false, Hope, 10, 0, 4)]
    [InlineData(true, Hope, 10, 0, 4)]
    [InlineData(false, Hope, 11, 0, 0)]
    [InlineData(true, Hope, 11, 0, 0)]
    public void CastNext_WithoutLegalRemovalTarget_UsesValuableFallback(bool stack, string name, int life, int draws, int gain)
    {
        RunSpell(stack, Interaction(name), 0, (game, caster) =>
        {
            caster.Life = life;
            var target = AddCreature(game.Seats[0], Body(5, 6));
            int librarySize = caster.Player.Library.Length;
            bool casts = draws + gain > 0;

            Assert.Equal(casts ? GoldfishCastResult.Progress : GoldfishCastResult.None, caster.Player.Policy.CastNext());

            Assert.False(target.Removed);
            Assert.Equal(life + gain, caster.Life);
            Assert.Equal(casts ? draws : 1, caster.Player.Hand.Count);
            Assert.Equal(librarySize - draws, caster.Player.Library.Length);
        });
    }

    /// <summary>Checks that Izzet Charm is held with no creature or only an oversized creature.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_WithoutCreatureCharmCanKill_HoldsIzzetCharm(bool stack, bool creature)
    {
        RunSpell(stack, Interaction(Charm), 0, (game, caster) =>
        {
            if (creature)
            {
                AddCreature(game.Seats[0], Body(5, 3));
            }

            Assert.Equal(GoldfishCastResult.None, caster.Player.Policy.CastNext());

            Assert.Contains(1, caster.Player.Hand);
            Assert.Empty(caster.Player.Graveyard);
        });
    }

    /// <summary>Checks the draw mode in a one-deck game without opponents.</summary>
    [Fact]
    public void CastNext_WithoutOpponents_DrawsTwoWithFlameOfAnor()
    {
        GoldfishPlayer player = AbstractGame(Interaction(Flame), null).Player!;
        int[] draws = [player.Library[^1], player.Library[^2]];

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.Equal(draws, player.Hand.ToArray());
        Assert.Contains(1, player.Graveyard);
    }

    /// <summary>Checks that the original and the Galvanic Iteration copy each draw two cards.</summary>
    [Fact]
    public void CastNext_WithFlameOfAnorCopiedInSoloGame_DrawsFour()
    {
        var iteration = Spell("Galvanic Iteration", 0) with { Types = CardType.Instant };
        GoldfishCard island = Land with { LandMana = new Mana(ManaColor.Blue, 1) };
        GoldfishCard mountain = Land with { LandMana = new Mana(ManaColor.Red, 1) };
        var game = new GoldfishGame(Deck([Blank], [Interaction(Flame), Land, island, mountain, iteration]),
            null, 7, 0, null, new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        GoldfishPlayer player = game.Player!;
        player.Open();
        PrepareMana(player, 3);
        player.Hand.Add(5);
        Assert.True(player.Cast(5));
        int[] draws = player.Library[^4..].ToArray().Reverse().ToArray();

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(draws, player.Hand.ToArray());
    }

    /// <summary>Guards proactive answer retention in a bracket game.</summary>
    [Theory]
    [InlineData(Hope)]
    [InlineData(Flame)]
    [InlineData(Charm)]
    [InlineData(Terminate)]
    public void CastNext_InBracketGame_HoldsAnswer(string name)
    {
        GoldfishPlayer player = AbstractGame(Interaction(name), PodProfile.ForBracket(3)).Player!;

        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());

        Assert.Contains(1, player.Hand);
        Assert.Empty(player.Graveyard);
    }

    /// <summary>Checks that a modal removal spell used to stop a win gives no life or cards.</summary>
    [Theory]
    [InlineData(Hope)]
    [InlineData(Flame)]
    public void Protect_WithModalRemovalToStopWin_OmitsOtherModes(string name)
    {
        var game = AbstractGame(Interaction(name), PodProfile.ForBracket(3), seed: 2);
        GoldfishPlayer player = game.Player!;
        game.Life = 10;
        int librarySize = player.Library.Length;

        Assert.True(player.Protect(Answer.Counterspell, stopWin: true));

        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(10, game.Life);
        Assert.Equal(librarySize, player.Library.Length);
    }

    /// <summary>Checks that Flame and its copy omit the draw mode when used for removal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_WithCopiedFlameAsRemoval_OmitsDrawsForBothSpells(bool stack)
    {
        RunTable(stack, CopiedFlameOpening(), 3, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            var magecraft = PrepareFlameCopy(player);
            var victim = AddCreature(game.Seats[0], Body(5, 5));
            int librarySize = player.Library.Length;
            int magecraftPower = magecraft.TemporaryPower;

            player.Policy.CastNext();

            Assert.DoesNotContain(1, player.Hand);
            Assert.True(victim.Removed);
            Assert.Equal(magecraftPower + 4, magecraft.TemporaryPower);
            Assert.Equal(librarySize, player.Library.Length);
            Assert.Empty(player.Hand);
        });
    }

    /// <summary>Checks that a copied Flame used to stop a win omits all draws.</summary>
    [Fact]
    public void Protect_WithCopiedFlameToStopWin_OmitsDrawsForBothSpells()
    {
        var game = new GoldfishGame(Deck([Blank], CopiedFlameOpening()), PodProfile.ForBracket(3), 2, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        GoldfishPlayer player = game.Player!;
        player.Open();
        PrepareMana(player, 3);
        var magecraft = PrepareFlameCopy(player);
        int librarySize = player.Library.Length;
        int magecraftPower = magecraft.TemporaryPower;

        Assert.True(player.Protect(Answer.Counterspell, stopWin: true));

        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(magecraftPower + 4, magecraft.TemporaryPower);
        Assert.Equal(librarySize, player.Library.Length);
        Assert.Empty(player.Hand);
    }

    private static GoldfishCard[] CopiedFlameOpening() =>
    [
        Interaction(Flame),
        Land,
        Land with { LandMana = new(ManaColor.Blue, 1) },
        Land with { LandMana = new(ManaColor.Red, 1) },
        Spell("Galvanic Iteration", 0) with { Types = CardType.Instant },
        Body(2, 2) with { Name = "Veyran, Voice of Duality" },
    ];

    private static GoldfishPlayer.Permanent PrepareFlameCopy(GoldfishPlayer player)
    {
        player.Resolve(6);
        player.Hand.Add(5);
        Assert.True(player.Cast(5));
        Assert.DoesNotContain(5, player.Hand);
        return Assert.Single(player.Board, permanent => permanent.Id == 6);
    }

    /// <summary>Creates a legal permanent for the requested removal mode.</summary>
    private static GoldfishCard Target(CardType type, int toughness) => type == CardType.Creature
        ? Body(4, toughness)
        : new GoldfishCard { Name = "Target", Types = type, IsPermanent = true };

    /// <summary>Profiles the printed modal spell or the single-mode removal guard.</summary>
    internal static GoldfishCard Interaction(string name) => name switch
    {
        Hope => Profile(Card(Hope, "Instant",
            "Choose one —\n• You gain 4 life.\n• Destroy target enchantment.\n• Put a +1/+1 counter on target creature.",
            "{W}", 1)).Library[0],
        Flame => Profile(Card(Flame, "Instant",
            "Choose one. If you control a Wizard as you cast this spell, you may choose two instead.\n"
            + "• Target player draws two cards.\n• Destroy target artifact.\n• Flame of Anor deals 5 damage to target creature.",
            "{1}{U}{R}", 3)).Library[0],
        Charm => Profile(Card(Charm, "Instant",
            "Choose one —\n• Counter target noncreature spell unless its controller pays {2}.\n"
            + "• Izzet Charm deals 2 damage to target creature.\n• Draw two cards, then discard two cards.",
            "{U}{R}", 2)).Library[0],
        _ => Profile(Card(Terminate, "Instant",
            "Destroy target creature. It can't be regenerated.", "{B}{R}", 2)).Library[0],
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_TargetDisappearsOrGainsHexproof_DoesNotDrawOrRetarget(bool remove)
    {
        Action? respond = null;
        RunTable(true, [Interaction(Flame), .. ManaLands], 6, (game, active) =>
        {
            var owner = game.Seats[0];
            var target = AddCreature(owner, Body(5, 5));
            int library = active.Player.Library.Length;
            respond = () =>
            {
                respond = null;
                if (remove)
                {
                    owner.Player.Remove(target);
                }
                else
                {
                    TableProtection.Grant(owner.Player);
                }
                AddCreature(owner, Body(3, 2));
            };
            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.Equal(StackOutcome.AllTargetsIllegal, game.StackPilot!.RootOutcome);
            Assert.Equal(library, active.Player.Library.Length);
            Assert.Empty(active.Player.Hand);
            Assert.Equal(remove, target.Removed);
            Assert.Contains(owner.Player.Board, piece => piece != target);
            Assert.Equal(3, active.Player.Board.Count(piece => piece.Tapped));
        }, beforePriority: () => respond?.Invoke());
    }

    [Fact]
    public void Resolve_CreatureGetsLarger_DamageIsStillMarked()
    {
        Action? respond = null;
        RunTable(true, [Interaction(Flame), .. ManaLands], 6, (game, active) =>
        {
            var target = AddCreature(game.Seats[0], Body(5, 5));
            respond = () =>
            {
                respond = null;
                target.PowerCounters++;
            };
            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.Equal(StackOutcome.Resolved, game.StackPilot!.RootOutcome);
            Assert.False(target.Removed);
            Assert.Equal(5, game.StackPilot.MarkedDamage(target));
            Assert.Empty(active.Player.Hand);
        }, beforePriority: () => respond?.Invoke());
    }

    [Fact]
    public void Resolve_ArtifactCreatureLosesArtifactType_CannotSwitchToDamageMode()
    {
        Action? respond = null;
        RunTable(true, [Interaction(Flame), .. ManaLands], 6, (game, active) =>
        {
            var target = AddCreature(game.Seats[0], Body(3, 3) with { Types = CardType.Creature | CardType.Artifact });
            respond = () =>
            {
                respond = null;
                target.SetFace(Body(3, 3));
            };
            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.Equal(StackOutcome.AllTargetsIllegal, game.StackPilot!.RootOutcome);
            Assert.False(target.Removed);
            Assert.Equal(0, game.StackPilot.MarkedDamage(target));
            Assert.Empty(active.Player.Hand);
        }, beforePriority: () => respond?.Invoke());
    }

    [Theory]
    [InlineData(true, "Hexproof", true)]
    [InlineData(false, "Hexproof", true)]
    [InlineData(true, "Shroud", false)]
    [InlineData(false, "Shroud", false)]
    public void Cast_ExplicitOwnedCreatureTarget_EnforcesTargetRestrictionsWithoutChoosingNewModes(bool stack, string text, bool legal)
    {
        RunSpell(stack, Interaction(Flame), 0, (game, active) =>
        {
            var target = AddCreature(active, Body(5, 7) with { OracleText = text });
            var p = active.Player;
            var cast = p.Cast(1, free: true, target: new TableRemoval.Target(active, target, p.Card(1).TableInteraction, active));
            Assert.Equal(legal, cast);
            Assert.False(target.Removed);
            Assert.Equal(legal ? 5 : 0, game.StackPilot?.MarkedDamage(target) ?? target.LegacyDamage);
            Assert.Equal(!legal, p.Hand.Contains(1));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_LocalRenamedMode_UsesPrintedDamageOnly(bool stack)
    {
        RunSpell(stack, LocalSpell(), 0, (game, active) =>
        {
            var target = AddCreature(game.Seats[0], Body(5, 3));
            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.True(target.Removed);
            Assert.Empty(active.Player.Hand);
            Assert.Equal(40, active.Life);
        });
    }

    [Fact]
    public void Profile_RemovalClauses_MatchPrintedChoiceOrReject()
    {
        Assert.Throws<InvalidDataException>(() => LocalSpell(count: 2));
        Assert.Throws<InvalidDataException>(() => LocalSpell(choice: 1));
        Assert.Throws<InvalidDataException>(() => LocalSpell(choice: 3));
        var disabled = GoldfishMerchantTests.LocalRules("""{"card":"Light of Hope","enabled":false}""");
        var data = Card(Hope, "Instant", Interaction(Hope).OracleText, "{W}", 1);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], disabled);
        var card = Assert.Single(library);
        Assert.Null(card.SpellMode);
        Assert.False(card.TableInteraction.IsSupported);
        Assert.False(AbstractGame(card, PodProfile.ForBracket(3), seed: 2).Player!.Protect(Answer.Counterspell, stopWin: true));
    }

    [Theory]
    [InlineData(false, Charm)]
    [InlineData(true, Charm)]
    [InlineData(false, Flame)]
    [InlineData(true, Flame)]
    public void CheckCombo_ModalPiece_PreservesRemovalTargetWithoutFallback(bool stack, string name)
    {
        RunTable(stack, [Interaction(name), .. ManaLands], 6, (game, caster) =>
        {
            var victim = Add(game.Seats[0].Player, Target(CardType.Creature, 2));
            int library = caster.Player.Library.Length;
            caster.Player.Policy.CheckCombo();
            Assert.True(victim.Removed);
            Assert.Equal(library, caster.Player.Library.Length);
            Assert.Equal(0, caster.CombosStopped);
            Assert.Same(caster, game.Winner);
        }, combo: new GoldfishCombo([name]));
    }

    [Fact]
    public void CheckCombo_RemovalTargetLeavesBeforeResolution_NoFallbackOrWin()
    {
        Action? respond = null;
        RunTable(true, [Interaction(Flame), .. ManaLands], 6, (game, caster) =>
        {
            var owner = game.Seats[0];
            var victim = AddCreature(owner, Body(3, 2));
            int library = caster.Player.Library.Length;
            respond = () =>
            {
                respond = null;
                owner.Player.RemoveFromBoard(victim);
            };
            caster.Player.Policy.CheckCombo();
            Assert.Null(respond);
            Assert.Equal(StackOutcome.AllTargetsIllegal, game.StackPilot!.RootOutcome);
            Assert.Equal(library, caster.Player.Library.Length);
            Assert.Null(game.Winner);
        }, beforePriority: () => respond?.Invoke(), combo: new GoldfishCombo([Flame]));
    }

    [Fact]
    public void ChooseInteraction_DamageWouldNotKill_PrefersDestroyingArtifactCreature()
    {
        var card = Interaction(Flame);
        var mode = card.SpellMode!;
        var reordered = card with { SpellMode = mode with { Removal = mode.Removal.Reverse().ToArray() } };
        var spell = reordered with { TableInteraction = card.TableInteraction with { ModalSource = reordered } };
        RunSpell(false, spell, 0, (game, caster) =>
        {
            var victim = Add(game.Seats[0].Player, Target(CardType.Creature, 6) with { Types = CardType.Artifact | CardType.Creature });
            var target = new TableRemoval.Target(game.Seats[0], victim, spell.TableInteraction, caster);
            Assert.True(caster.Player.Cast(1, free: true, target: target));
            Assert.True(victim.Removed);
        });
    }

    private static GoldfishCard LocalSpell(int count = 3, int choice = 2)
    {
        const string text = "Choose one —\n• You gain 3 life.\n• Aurora deals 3 damage to target creature.";
        var rules = GoldfishMerchantTests.LocalRules($$"""
            {
              "card":"Aurora","note":"Prefer removal.",
              "spellMode":{
                "type":"instant","action":"gainLife","count":3,"choice":1,
                "lines":["Choose one —","• You gain 3 life.","• Aurora deals 3 damage to target creature."],
                "removal":[{"choice":{{choice}},"action":"damage","target":"creature","count":{{count}} }]
              }
            }
            """);
        var (_, library) = GoldfishCardProfiler.ProfileCards([
            new DeckCardEntry { Card = Card("Aurora", "Instant", text, "{R}", 1), Quantity = 1 },
        ], rules);
        return Assert.Single(library);
    }

    private static void RunSpell(bool stack, GoldfishCard spell, int otherCards, Action<TableGame, TableGame.Seat> verify)
    {
        RunTable(stack, [spell, .. ManaLands], 6, (game, caster) =>
        {
            caster.Player.Draw(otherCards);
            verify(game, caster);
        });
    }

    private static void RunTable(bool stack, GoldfishCard[] opening, int landCount,
        Action<TableGame, TableGame.Seat> verify, Action? beforePriority = null, GoldfishCombo? combo = null)
    {
        var decks = Create();
        decks[2] = Deck([Blank], opening, combo is null ? [] : [combo]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => beforePriority?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool verified = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                verified = true;
                PrepareMana(seat.Player, landCount);
                verify(game, seat);
            }
        });
        Assert.True(verified);
        Assert.Null(pilot?.StopReason);
    }

    private static GoldfishCard[] ManaLands =>
    [
        Land, Land with { LandMana = new Mana(ManaColor.Blue, 1) },
        Land with { LandMana = new Mana(ManaColor.Red, 1) },
        Land with { LandMana = new Mana(ManaColor.Black, 1) },
        Land with { LandMana = new Mana(ManaColor.Blue, 1) },
        Land with { LandMana = new Mana(ManaColor.Black, 1) },
    ];

    /// <summary>Leaves only the test spell in hand and puts the fixture lands in play.</summary>
    private static void PrepareMana(GoldfishPlayer player, int landCount = 6)
    {
        player.Hand.Clear();
        player.Hand.Add(1);
        for (int id = 2; id <= landCount + 1; id++)
        {
            player.EnterLand(id);
        }
    }

    /// <summary>Builds the same spell and mana fixture for an abstract game.</summary>
    // The additional library card enables graveyard tracking in the single-spell fixture.
    private static GoldfishGame AbstractGame(GoldfishCard spell, PodProfile? profile, int seed = 7)
    {
        var game = new GoldfishGame(Deck([Blank], [spell, .. ManaLands, Spell("Galvanic Iteration", 0) with { Types = CardType.Instant }]), profile, seed, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Player!.Open();
        PrepareMana(game.Player!);
        return game;
    }

    /// <summary>Creates a creature with controlled power, toughness and Dragon subtype.</summary>
    private static GoldfishCard Body(int power, int toughness, bool dragon = false) =>
        Creature("Creature", power) with
        {
            Toughness = toughness,
            CreatureSubtypes = dragon ? ["Dragon"] : [],
        };
}
