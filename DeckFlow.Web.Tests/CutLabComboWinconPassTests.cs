using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for closing-power role assignment from qualifying complete combos.</summary>
public sealed class CutLabComboWinconPassTests
{
    [Theory]
    [InlineData("Win the game")]
    [InlineData("win the game")]
    [InlineData("Infinite damage")]
    [InlineData("Infinite combat damage")]
    [InlineData("Infinite life loss")]
    [InlineData("Infinite life loss for each opponent")]
    [InlineData("Infinite lifeloss")]
    [InlineData("Infinite drain")]
    [InlineData("Each opponent loses the game")]
    [InlineData("Infinite +1/+1 counters")]
    [InlineData("Infinite +1/+1 counters on creatures you control")]
    [InlineData("Infinite card draw")]
    [InlineData("  Infinite damage  ")]
    [InlineData("Infinite creature tokens")]
    [InlineData("Infinite artifact tokens")]
    [InlineData("Infinite Clue tokens")]
    [InlineData("Infinite lifegain")]
    [InlineData("Infinite untap")]
    [InlineData("Infinite self-mill")]
    [InlineData("Infinite draw triggers")]
    [InlineData("Infinite ETB")]
    [InlineData("Infinite storm count")]
    // Synthetic result to distinguish beneficiary wording.
    [InlineData("Infinite self-mill for target player")]
    public void IsQualifyingResult_QualifyingResult_ReturnsTrue(string result)
    {
        Assert.True(CutLabComboWinconPass.IsQualifyingResult(result));
    }

    [Theory]
    [InlineData("Infinite mana")]
    [InlineData("Infinite colorless mana")]
    [InlineData("Infinite colored mana")]
    [InlineData("Infinite red mana")]
    [InlineData("Infinite Treasure tokens")]
    [InlineData("Draw the game")]
    [InlineData("Lose the game")]
    [InlineData("Near-infinite tapped Treasure tokens")]
    [InlineData("")]
    public void IsQualifyingResult_ExcludedResult_ReturnsFalse(string result)
    {
        Assert.False(CutLabComboWinconPass.IsQualifyingResult(result));
    }

    [Theory]
    [InlineData("Infinite Powerstone tokens")]
    [InlineData("Infinite tapped Powerstone tokens")]
    [InlineData("Infinite card draw for opponents")]
    [InlineData("Infinite Clue tokens for opponents")]
    // Synthetic result to distinguish beneficiary wording.
    [InlineData("Infinite card draw for target opponent")]
    public void IsQualifyingResult_PowerstoneOrOpponentBenefit_ReturnsFalse(string result)
    {
        Assert.False(CutLabComboWinconPass.IsQualifyingResult(result));
    }

    [Fact]
    public void Apply_ComboDataUnavailable_ReturnsRolesUnchanged()
    {
        IReadOnlyList<string> roles = ["other"];
        Assert.Same(roles, CutLabComboWinconPass.Apply(false, CompleteMembership(), roles));
    }

    [Fact]
    public void Apply_NullMembership_ReturnsRolesUnchanged()
    {
        IReadOnlyList<string> roles = ["other"];
        Assert.Same(roles, CutLabComboWinconPass.Apply(true, null, roles));
    }

    [Fact]
    public void Apply_OnlyNearComboQualifies_ReturnsRolesUnchanged()
    {
        IReadOnlyList<string> roles = ["other"];
        CutLabCardComboMembership membership = new(
            [new SpellbookCombo(["Piece", "Partner"], ["Infinite mana"], "Mana.")],
            [new SpellbookAlmostCombo("Missing", ["Piece"], ["Win the game"], "Win.")]);
        Assert.Same(roles, CutLabComboWinconPass.Apply(true, membership, roles));
    }

    [Fact]
    public void Apply_QualifyingCompleteCombo_AddsWinconsInCanonicalOrder()
    {
        Assert.Equal(["ramp", "wincons"], CutLabComboWinconPass.Apply(true, CompleteMembership(), ["ramp"]));
        Assert.Equal(["wincons"], CutLabComboWinconPass.Apply(true, CompleteMembership(), ["other"]));
    }

    [Fact]
    public void Apply_AlreadyWincon_DoesNotDuplicate()
    {
        IReadOnlyList<string> roles = ["wincons"];
        Assert.Same(roles, CutLabComboWinconPass.Apply(true, CompleteMembership(), roles));
    }

    private static CutLabCardComboMembership CompleteMembership() =>
        new([new SpellbookCombo(["Piece", "Partner"], ["Win the game"], "Win.")], []);
}
