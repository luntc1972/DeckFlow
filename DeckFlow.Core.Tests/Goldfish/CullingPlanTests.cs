using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ForecastGapTests;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class CullingPlanTests
{
    private static readonly GoldfishCard Culling = Read("Culling the Weak", "Instant",
        "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.", "{B}", 1);
    private static readonly GoldfishCard Elves = Read("Llanowar Elves", "Creature — Elf Druid",
        "{T}: Add {G}.", "{G}", 1, 1, 1) with
    { PermanentMana = new Mana(ManaColor.Green, 1) };
    private static readonly GoldfishCard Cadet = Read("Eager Cadet", "Creature — Human Soldier", "", "{W}", 1, 1, 1);
    private static readonly GoldfishCard Artist = Read("Storm-Kiln Artist", "Creature — Dwarf Shaman",
        "Storm-Kiln Artist gets +1/+0 for each artifact you control.\n"
        + "Magecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token.",
        "{3}{R}", 4, 2, 2);
    private static readonly GoldfishCard SixManaPayoff = Read("Test Brute", "Creature — Beast", "", "{5}{B}", 6, 6, 6);
    private static readonly GoldfishCard EightManaPayoff = Read("Test Horror", "Creature — Horror", "", "{7}{B}", 8, 8, 8);

    /// <summary>Requires enough mana for the payoff after sacrificing a ready mana creature.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CullingSacrificesManaCreature_RequiresReplacementMana(bool extraLand)
    {
        // Spend one Swamp on Culling, then sacrifice the Elves. Four black plus one Swamp is five, or six with the third Swamp.
        RunManaCreatureScenario(extraLand);
    }

    /// <summary>Requires a separate victim for each copy of Culling the Weak.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_TwoCullingRituals_RequireTwoSacrifices(bool secondCreature)
    {
        var payoff = Read("Test Giant", "Creature — Giant", "", "{6}{B}", 7, 7, 7);

        // One Swamp pays for the first Culling. The second spends one of its four black and replaces it with four, reaching seven.
        RunScenario([Culling, Culling, payoff], [Swamp], secondCreature ? [Cadet, Cadet] : [Cadet], null, (pilot, _) =>
        {
            var player = pilot.Player;
            AssertLine(player, secondCreature, payoffId: 3);
            Assert.Equal(secondCreature ? 0 : 1, player.Board.Count(p => p.Card == Cadet));
        });
    }

    /// <summary>Requires replacement mana when sacrificing Storm-Kiln Artist before Dark Ritual.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CullingSacrificesStormKilnArtist_RequiresReplacementMana(bool extraLand)
    {
        var tomb = Read("Ancient Tomb", "Land", "{T}: Add {C}{C}. Ancient Tomb deals 2 damage to you.")
            with
        { LandMana = new Mana(ManaColor.Colorless, 2) };

        // Swamp into Culling gives four black, then Dark Ritual spends one and adds three, leaving six and no Treasure.
        // Dark Ritual first can add only one Treasure. Ancient Tomb supplies two mana for the eight-mana payoff.
        RunScenario([Culling, DarkRitual, EightManaPayoff], extraLand ? [Swamp, tomb] : [Swamp], [Artist], null, (pilot, _) =>
        {
            var player = pilot.Player;
            AssertLine(player, extraLand, payoffId: 3);
            Assert.Equal(!extraLand, player.Board.Exists(p => p.Card == Artist));
        });
    }

    /// <summary>Counts both Treasures when the lower-power creature is sacrificed and the Artist survives.</summary>
    [Fact]
    public void CastNext_CullingSacrificesLowerPowerCreature_CountsBothTreasures()
    {
        // Swamp into Culling gives four black, then Dark Ritual nets two. The surviving Artist adds two Treasures for eight total.
        RunScenario([Culling, DarkRitual, EightManaPayoff], [Swamp], [Cadet, Artist], null, (pilot, _) =>
        {
            var player = pilot.Player;
            AssertLine(player, shouldCast: true, payoffId: 3);
            Assert.DoesNotContain(player.Board, p => p.Card == Cadet);
            Assert.Contains(player.Board, p => p.Card == Artist);
        });
    }

    /// <summary>Declines Rhystic Study taxes when Culling leaves no mana to spare for the payoff.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CullingWithRhysticStudy_PreservesPayoffMana(bool extraLand)
    {
        var study = Read("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3);

        // After paying one Swamp and sacrificing the Elves, Culling leaves four black plus one or two Swamps.
        // Only two remaining Swamps reach six for the payoff, with zero mana left for either tax.
        RunManaCreatureScenario(extraLand, study);
    }

    private static void RunManaCreatureScenario(bool extraLand, GoldfishCard? study = null)
    {
        RunScenario([Culling, SixManaPayoff], extraLand ? [Swamp, Swamp, Swamp] : [Swamp, Swamp], [Elves], study, (pilot, rival) =>
        {
            var player = pilot.Player;
            var elves = Assert.Single(player.Board, p => p.Card == Elves);
            var readyElves = new GoldfishPlayer.Permanent(Elves, elves.Id, elves.Entered - 1, false, false, elves.Power);
            player.Board[player.Board.IndexOf(elves)] = readyElves;
            Assert.True(player.Ready(readyElves));
            Assert.False(readyElves.Tapped);

            AssertLine(player, extraLand, payoffId: 2, studyingRival: study is null ? null : rival);
            Assert.Equal(!extraLand, player.Board.Exists(p => p.Card == Elves));
        });
    }

    private static void AssertLine(GoldfishPlayer player, bool shouldCast, int payoffId, TableGame.Seat? studyingRival = null)
    {
        int castsBefore = player.SpellsCastThisTurn;
        int rivalCardsBefore = studyingRival?.Player.Library.Length ?? 0;
        var result = player.Policy.CastNext();
        int casts = player.SpellsCastThisTurn - castsBefore;

        if (studyingRival is not null)
        {
            Assert.Equal(casts, rivalCardsBefore - studyingRival.Player.Library.Length);
        }

        Assert.Equal(shouldCast, result == GoldfishCastResult.Progress);
        Assert.Equal(shouldCast ? payoffId : 0, casts);
        Assert.Equal(shouldCast ? Array.Empty<int>() : Enumerable.Range(1, payoffId).ToArray(), player.Hand.ToArray());
        Assert.Equal(shouldCast, player.Board.Exists(p => p.Id == payoffId));
    }
}
