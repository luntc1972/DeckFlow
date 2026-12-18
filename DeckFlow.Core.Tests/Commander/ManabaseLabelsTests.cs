using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Tests.Commander;

/// <summary>Tests the labels shared by Manabase reports and play-experience selection.</summary>
public sealed class ManabaseLabelsTests
{
    /// <summary>Checks the display label for each mode and the default for unknown modes.</summary>
    [Theory]
    [InlineData(ManabaseMode.Casual, "Casual")]
    [InlineData(ManabaseMode.Focused, "Focused")]
    [InlineData(ManabaseMode.Cedh, "cEDH")]
    [InlineData((ManabaseMode)(-1), "Casual")]
    public void Mode_AnalysisMode_ReturnsExpectedLabel(ManabaseMode mode, string expected)
    {
        Assert.Equal(expected, ManabaseLabels.Mode(mode));
    }
}
