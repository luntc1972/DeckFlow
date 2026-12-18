using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Tests.Commander;

/// <summary>Tests how the parser distinguishes numeric, current, and legacy tier references.</summary>
public sealed class CommanderTierReferenceParserTests
{
    private readonly CommanderTierReferenceParser _parser = new(CommanderRuleset.LoadEmbedded());

    [Theory]
    [InlineData("1", 1, CommanderTierReferenceForm.Number)]
    [InlineData(" 2 ", 2, CommanderTierReferenceForm.Number)]
    [InlineData("3", 3, CommanderTierReferenceForm.Number)]
    [InlineData("4", 4, CommanderTierReferenceForm.Number)]
    [InlineData("5", 5, CommanderTierReferenceForm.Number)]
    [InlineData("Exhibition", 1, CommanderTierReferenceForm.CurrentName)]
    [InlineData("Battlecruiser", 2, CommanderTierReferenceForm.CurrentName)]
    [InlineData("Clash", 3, CommanderTierReferenceForm.CurrentName)]
    [InlineData("  high-POWER  ", 4, CommanderTierReferenceForm.CurrentName)]
    [InlineData("Unlimited", 5, CommanderTierReferenceForm.CurrentName)]
    [InlineData("Core", 2, CommanderTierReferenceForm.LegacyName)]
    [InlineData("Upgraded", 3, CommanderTierReferenceForm.LegacyName)]
    [InlineData(" OPTIMIZED ", 4, CommanderTierReferenceForm.LegacyName)]
    [InlineData("cEDH", 5, CommanderTierReferenceForm.LegacyName)]
    public void TryParse_RecognizedReference_ReturnsTierAndForm(
        string reference,
        int number,
        CommanderTierReferenceForm expectedForm)
    {
        Assert.True(_parser.TryParse(reference, out var tier, out var actualForm));
        Assert.Equal(number, tier!.Number);
        Assert.Equal(expectedForm, actualForm);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("0")]
    [InlineData("6")]
    [InlineData("+3")]
    [InlineData("03")]
    [InlineData(" ")]
    [InlineData(null)]
    public void TryParse_UnknownReference_ReturnsFalse(string? reference)
    {
        Assert.False(_parser.TryParse(reference, out var tier, out _));
        Assert.Null(tier);
    }

    [Fact]
    public void TryResolveTier_ValidNumberAndDifferentName_ResolvesNumber()
    {
        Assert.True(_parser.TryResolveTier(3, "Battlecruiser", out var tier));
        Assert.Equal(3, tier!.Number);
    }

    [Theory]
    [InlineData("Clash", 3)]
    [InlineData("Upgraded", 3)]
    [InlineData("  High-Power  ", 4)]
    public void TryResolveTier_NullNumberAndValidName_ResolvesName(string name, int expectedNumber)
    {
        Assert.True(_parser.TryResolveTier(null, name, out var tier));
        Assert.Equal(expectedNumber, tier!.Number);
    }

    [Theory]
    [InlineData(6, "Clash")]
    [InlineData(null, null)]
    public void TryResolveTier_UnmatchedNumberOrMissingReference_ReturnsFalse(int? number, string? name)
    {
        Assert.False(_parser.TryResolveTier(number, name, out var tier));
        Assert.Null(tier);
    }
}
