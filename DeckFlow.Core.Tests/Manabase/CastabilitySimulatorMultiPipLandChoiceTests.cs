using System.Collections.Generic;
using System.Linq;

using DeckFlow.Core.Manabase;

using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Verifies that land choice keeps prioritizing Blue until it can pay every Blue pip.
/// The source counts come from <see href="https://www.channelfireball.com/articles/how-many-sources-do-you-need-to-consistently-cast-your-spells/">Frank Karsten's 99-card table</see>
/// for a 41-land deck. Conditioning on hitting land drops isolates colored mana availability.
/// </summary>
public sealed class CastabilitySimulatorMultiPipLandChoiceTests
{
    private const double MinimumConditionalPercent = 85.0;
    private const int SimulationTrials = 4_000;

    [Fact]
    public void PlayOneLand_MixedColorMultiPipOnSlackTurn_PlaysTappedFixer()
    {
        string? chosen = CastabilitySimulator.PlayOneLandChoiceForTest(
            [[ManaColor.Blue]],
            [("Island", [ManaColor.Blue], false), ("Tapped Black Land", [ManaColor.Black], true)],
            [(ManaColor.Blue, 2), (ManaColor.Black, 1)],
            currentTurn: 2,
            turn: 3);

        Assert.True(chosen == "Tapped Black Land",
            $"The tapped black source must enter on turn two to produce black for {{U}}{{U}}{{B}} on turn three. Played: {chosen}.");
    }

    [Fact]
    public void PlayOneLand_MixedColorMultiPipOnCastTurn_PlaysUntappedIsland()
    {
        string? chosen = CastabilitySimulator.PlayOneLandChoiceForTest(
            [[ManaColor.Blue]],
            [("Island", [ManaColor.Blue], false), ("Tapped Black Land", [ManaColor.Black], true)],
            [(ManaColor.Blue, 2), (ManaColor.Black, 1)],
            currentTurn: 2,
            turn: 2);

        Assert.True(chosen == "Island",
            $"Only the untapped Island can contribute mana on the cast turn. Played: {chosen}.");
    }

    [Fact]
    public void PlayOneLand_SingleColorMultiPipOnSlackTurn_PlaysUntappedIsland()
    {
        string? chosen = CastabilitySimulator.PlayOneLandChoiceForTest(
            [[ManaColor.Blue]],
            [("Island", [ManaColor.Blue], false), ("Tapped Blue Land", [ManaColor.Blue], true)],
            [(ManaColor.Blue, 2)],
            currentTurn: 2,
            turn: 3);

        Assert.True(chosen == "Island",
            $"The tapped blue land adds no new color, while Island provides the second blue pip immediately. Played: {chosen}.");
    }

    [Fact]
    public void PlayOneLand_DualLandCoversOnlyOneOfTwoColoredPips_PlaysOnColorLand()
    {
        string? chosen = CastabilitySimulator.PlayOneLandChoiceForTest(
            [[ManaColor.White, ManaColor.Blue]],
            [("Mountain", [ManaColor.Red], false), ("Island", [ManaColor.Blue], false)],
            [(ManaColor.White, 1), (ManaColor.Blue, 1)],
            currentTurn: 2,
            turn: 2);

        Assert.True(chosen == "Island",
            $"The dual land can pay only one colored pip, so Island must supply the other. Played: {chosen}.");
    }

    [Fact]
    public void PlayOneLand_SeparateLandsCoverBothColoredPips_PlaysFirstUntappedLand()
    {
        string? chosen = CastabilitySimulator.PlayOneLandChoiceForTest(
            [[ManaColor.White], [ManaColor.Blue]],
            [("Mountain", [ManaColor.Red], false), ("Island", [ManaColor.Blue], false)],
            [(ManaColor.White, 1), (ManaColor.Blue, 1)],
            currentTurn: 2,
            turn: 2);

        Assert.True(chosen == "Mountain",
            $"Both colored pips are already payable, so the first untapped land is sufficient. Played: {chosen}.");
    }

    [Fact]
    public void PlayOneLand_TwoDualLandsCoverOnlyTwoOfThreeColoredPips_PlaysOnColorLand()
    {
        string? chosen = CastabilitySimulator.PlayOneLandChoiceForTest(
            [[ManaColor.White, ManaColor.Blue], [ManaColor.White, ManaColor.Blue]],
            [("Mountain", [ManaColor.Red], false), ("Island", [ManaColor.Blue], false)],
            [(ManaColor.White, 2), (ManaColor.Blue, 1)],
            currentTurn: 2,
            turn: 2);

        Assert.True(chosen == "Island",
            $"The two dual lands can pay both white pips if Island supplies blue. Played: {chosen}.");
    }

    [Theory]
    [InlineData(0, 2, 30)]
    [InlineData(1, 2, 28)]
    [InlineData(0, 3, 36)]
    [InlineData(0, 4, 39)]
    public void Simulate_MultipleSameColorPips_MeetsMinimumConditionalCastability(
        int genericMana, int bluePips, int blueSources)
    {
        double conditional = ConditionalCastability(genericMana, bluePips, blueSources);

        Assert.True(conditional >= MinimumConditionalPercent,
            $"Expected at least {MinimumConditionalPercent:F1}% conditional castability, got {conditional:F1}%.");
    }

    [Theory]
    [InlineData(0, 19, 89.0, 95.0)]
    [InlineData(1, 19, 89.0, 95.0)]
    [InlineData(2, 18, 92.0, 96.0)]
    [InlineData(5, 14, 93.0, 97.0)]
    public void Simulate_SingleColorPip_StaysWithinPinnedConditionalCastability(
        int genericMana, int blueSources, double minimum, double maximum)
    {
        double conditional = ConditionalCastability(genericMana, bluePips: 1, blueSources: blueSources);

        Assert.InRange(conditional, minimum, maximum);
    }

    private static double ConditionalCastability(int genericMana, int bluePips, int blueSources)
    {
        int manaValue = genericMana + bluePips;
        var colored = new SpellRequirement
        {
            Name = "Probe",
            ManaValue = manaValue,
            Pips = new Dictionary<ManaColor, int> { [ManaColor.Blue] = bluePips },
            IsCommander = true,
        };
        ManabaseDeck coloredDeck = CreateDeck(colored, blueSources);

        // Keep the probe name so both simulations use the same seeded shuffles.
        SpellRequirement plain = colored with { Pips = new Dictionary<ManaColor, int>() };
        ManabaseDeck plainDeck = coloredDeck with { Spells = [plain] };

        int EarlyCastPercent(ManabaseDeck deck, SpellRequirement spell)
        {
            return CastabilitySimulator.Simulate(deck, 99, spell, 10, 0, trials: SimulationTrials)
                .EarlyCastPercents[manaValue - 1];
        }

        int coloredPercent = EarlyCastPercent(coloredDeck, colored);
        int manaPercent = EarlyCastPercent(plainDeck, plain);

        Assert.True(manaPercent > 0, $"The generic-only control must be castable by turn {manaValue} in some trials.");
        return 100.0 * coloredPercent / manaPercent;
    }

    private static ManabaseDeck CreateDeck(SpellRequirement spell, int blueSources)
    {
        return new ManabaseDeck
        {
            TotalCards = 100,
            CommanderCount = 1,
            Sources = Enumerable.Range(0, 41)
                .Select(i => new ManaSource
                {
                    Name = $"L{i}",
                    Produces = [i < blueSources ? ManaColor.Blue : ManaColor.Red],
                })
                .ToArray(),
            Spells = [spell],
            AverageManaValue = 3.5,
            IsSingleton = true,
        };
    }
}
