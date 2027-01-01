using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ChosenSweepLifeTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks ritual order, resource use, and survival through actual spell selection.</summary>
public sealed class RitualOrderTests
{
    private static readonly GoldfishCard Tower = Profile(Card("Command Tower", "Land",
        "{T}: Add one mana of any color in your commander's color identity.") with
    {
        ProducedMana = ["B", "R"],
    }).Library[0];
    private static readonly GoldfishCard Pyretic = Read("Pyretic Ritual", "Instant", "Add {R}{R}{R}.", "{1}{R}", 2);
    private static readonly GoldfishCard Cabal = Read("Cabal Ritual", "Instant",
        "Add {B}{B}{B}.\nThreshold — Add {B}{B}{B}{B}{B} instead if seven or more cards are in your graveyard.", "{1}{B}", 2);
    private static readonly GoldfishCard Victim = Read("Victim", "Creature", "", "{3}{B}", 4, 4, 4);

    /// <summary>Skips the payable red ritual when casting just the black ritual funds Toxic Deluge.</summary>
    [Fact]
    public void CastNext_WithPyreticBeforeCabal_CastsOnlyCabalAndDeluge()
    {
        RunRitualTable(Sweep("Toxic Deluge"), [Tower, Swamp], [Pyretic, Cabal], (caster, victim) =>
        {
            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Equal(new[] { 4 }, caster.Player.Hand.ToArray());
            Assert.Equal(new[] { 5, 1 }, caster.Player.Graveyard.ToArray());
            Assert.True(victim.Removed);
            Assert.Equal(6, caster.Life);
            Assert.Equal(0, caster.Player.Mana.Available);
        });
    }

    /// <summary>Reverses hand order when one Swamp requires Dark Ritual before Cabal Ritual to pay for Damnation.</summary>
    [Fact]
    public void CastNext_WithCabalBeforeDarkOnOneSwamp_CastsBothInReverseOrder()
    {
        RunRitualTable(Sweep("Damnation"), [Swamp], [Cabal, Ritual], (caster, victim) =>
        {
            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Equal(new[] { 4, 3, 1 }, caster.Player.Graveyard.ToArray());
            Assert.Empty(caster.Player.Hand);
            Assert.True(victim.Removed);
            Assert.Equal(10, caster.Life);
            Assert.Equal(0, caster.Player.Mana.Available);
        });
    }

    /// <summary>Preserves successful hand order and remaining mana even when Dark Ritual alone could pay.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void CastNext_WithWorkingHandOrder_KeepsTheExistingRitualSequence(bool shorterPlanExists, int remainingMana)
    {
        GoldfishCard[] lands = shorterPlanExists ? [Swamp, Swamp] : [Swamp];
        GoldfishCard[] rituals = shorterPlanExists ? [Cabal, Ritual] : [Ritual, Cabal];
        RunRitualTable(Sweep("Damnation"), lands, rituals, (caster, victim) =>
        {
            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Equal(new[] { lands.Length + 2, lands.Length + 3, 1 }, caster.Player.Graveyard.ToArray());
            Assert.Empty(caster.Player.Hand);
            Assert.True(victim.Removed);
            Assert.Equal(10, caster.Life);
            Assert.Equal(remainingMana, caster.Player.Mana.Available);
        });
    }

    /// <summary>Finds no plan for eight black rituals when the intended spell requires two white mana.</summary>
    [Fact]
    public void CastNext_WithEightRitualsAndUnpayableColors_SpendsNothing()
    {
        var wrath = Read("Wrath of God", "Sorcery", "Destroy all creatures. They can't be regenerated.", "{2}{W}{W}", 4);
        RunRitualTable(wrath, [Swamp], Enumerable.Repeat(Ritual, 8).ToArray(), (caster, victim) =>
        {
            GoldfishPlayer player = caster.Player;
            Assert.Null(player.Mana.PlanRituals(player.CostToPay(1, out int tax), tax, excluded: 1));
            AssertHeld(caster);
            Assert.False(victim.Removed);
        });
    }

    /// <summary>Skips a lethal two-ritual sequence when one Dark Ritual can fund the sweep safely.</summary>
    [Fact]
    public void CastNext_WithLethalHandOrder_ChoosesTheSurvivableSubset()
    {
        RunRitualTable(Sweep("Damnation"), [Swamp, Swamp], [Cabal, Ritual], (caster, victim) =>
        {
            var player = caster.Player;
            player.Resolve(6);
            player.Hand.Clear();
            player.Hand.AddRange([1, 4, 5]);
            caster.Life = 3;

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(4, Assert.Single(player.Hand));
            Assert.Equal(new[] { 5, 1 }, player.Graveyard.ToArray());
            Assert.True(victim.Removed);
            Assert.Equal(1, caster.Life);
            Assert.Equal(0, player.Mana.Available);
        }, CastLifeBudgetTests.Blessing);
    }

    /// <summary>Chooses Dark Ritual alone before trying the longer Cabal Ritual and Dark Ritual sequence.</summary>
    [Fact]
    public void PlanRituals_WithFailedHandOrder_ChoosesTheFewestRituals()
    {
        RunRitualTable(Sweep("Damnation"), [Tower, Swamp], [Pyretic, Cabal, Ritual], (caster, _) =>
        {
            GoldfishPlayer player = caster.Player;
            int[] manaLeft = [-1];
            var plan = player.Mana.PlanRituals(player.CostToPay(1, out int tax), tax, excluded: 1, manaLeft: manaLeft);

            Assert.NotNull(plan);
            Assert.Equal(6, Assert.Single(plan));
            Assert.Equal(0, manaLeft[0]);
        });
    }

    /// <summary>Chooses Cabal Ritual before Dark Ritual when either one can fund Toxic Deluge.</summary>
    [Fact]
    public void CastNext_WithEqualLengthRitualPlans_ChoosesTheFirstInHandOrder()
    {
        RunRitualTable(Sweep("Toxic Deluge"), [Tower, Swamp], [Pyretic, Cabal, Ritual], (caster, victim) =>
        {
            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Equal(new[] { 5, 1 }, caster.Player.Graveyard.ToArray());
            Assert.Equal(new[] { 4, 6 }, caster.Player.Hand.ToArray());
            Assert.True(victim.Removed);
        });
    }

    /// <summary>Holds an unpayable white sweep with a large set of red and black ritual sequences.</summary>
    [Fact]
    public void PlanRituals_WithEightMixedRitualsAndUnpayableColors_ReturnsNull()
    {
        var wrath = Read("Wrath of God", "Sorcery", "Destroy all creatures. They can't be regenerated.", "{2}{W}{W}", 4);
        var desperate = Read("Desperate Ritual", "Instant", "Add {R}{R}{R}.", "{1}{R}", 2);
        var rite = Read("Rite of Flame", "Sorcery", "Add {R}{R}.", "{R}", 1);
        var song = Read("Seething Song", "Instant", "Add {R}{R}{R}{R}{R}.", "{2}{R}", 3);
        RunRitualTable(wrath, [Tower, Swamp], [Ritual, Pyretic, Cabal, desperate, rite, Ritual, song, Cabal], (caster, victim) =>
        {
            GoldfishPlayer player = caster.Player;
            Assert.Null(player.Mana.PlanRituals(player.CostToPay(1, out int tax), tax, excluded: 1));
            AssertHeld(caster);
            Assert.False(victim.Removed);
        });
    }

    /// <summary>Uses a modal ritual without a target to fund an artifact creature.</summary>
    [Fact]
    public void CastNext_WithKonstrariCharm_CastsProteusMachine()
    {
        var machine = Read("Proteus Machine", "Artifact Creature", "", "{3}", 3, 2, 2);
        var charm = Read("Konstrari Charm", "Instant", "Choose one —\n"
            + "• Konstrari Charm deals 6 damage to target creature with flying.\n"
            + "• Put two +1/+1 counters on target creature. It gains trample until end of turn.\n"
            + "• Add {C}{C}{C}.", "{R}{G}", 2);
        var desperate = Read("Desperate Ritual", "Instant — Arcane", "Add {R}{R}{R}.", "{1}{R}", 2);
        RunRitualTable(machine, [BasicLand("Mountain", "R"), BasicLand("Forest", "G")], [charm, desperate], (caster, _) =>
        {
            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.Contains(caster.Player.Board, permanent => permanent.Card.Name == machine.Name);
            Assert.Equal(new[] { 5 }, caster.Player.Hand.ToArray());
        });
    }

    private static void RunRitualTable(GoldfishCard spell, GoldfishCard[] lands, GoldfishCard[] rituals,
        Action<TableGame.Seat, GoldfishPlayer.Permanent> verify, params GoldfishCard[] extras)
    {
        RunTable([spell, .. lands, .. rituals, .. extras], lands.Length, (game, caster) =>
        {
            caster.Player.Hand.AddRange(Enumerable.Range(lands.Length + 2, rituals.Length));
            caster.Life = 10;
            verify(caster, AddCreature(game.Seats[0], Victim));
        });
    }
}
