using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Xunit;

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
    [InlineData(Hope, CardType.Enchantment, 0)]
    [InlineData(Flame, CardType.Artifact, 0)]
    [InlineData(Flame, CardType.Creature, 5)]
    [InlineData(Charm, CardType.Creature, 2)]
    [InlineData(Terminate, CardType.Creature, 8)]
    public void CastNext_WithLegalRemovalTarget_UsesOnlyRemoval(string name, CardType type, int toughness)
    {
        RunSpell(Interaction(name), 0, (game, caster) =>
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
    [InlineData(Flame, 40, 2, 0)]
    [InlineData(Hope, 10, 0, 4)]
    [InlineData(Hope, 11, 0, 0)]
    public void CastNext_WithoutLegalRemovalTarget_UsesValuableFallback(string name, int life, int draws, int gain)
    {
        RunSpell(Interaction(name), 0, (game, caster) =>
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
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_WithoutCreatureCharmCanKill_HoldsIzzetCharm(bool creature)
    {
        RunSpell(Interaction(Charm), 0, (game, caster) =>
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
    [Fact]
    public void CastNext_WithCopiedFlameAsRemoval_OmitsDrawsForBothSpells()
    {
        RunTable(CopiedFlameOpening(), 3, (game, caster) =>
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
    private static GoldfishCard Interaction(string name) => name switch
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
}
