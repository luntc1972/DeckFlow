using DeckFlow.Web.Services;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Scryfall;

public sealed class PastedCardNamesTests
{
    [Fact]
    public void Read_DeckSiteLines_ReturnsNames()
        => Assert.Equal(new[] { "Sol Ring", "Island", "Forest" },
            PastedCardNames.Read(" 1 Sol Ring (CMR) 472\r\n2x Island\n\nsol ring\r3X Forest"));

    [Fact]
    public void Read_NameStartingWithDigits_Kept()
        => Assert.Equal("1996 World Champion", Assert.Single(PastedCardNames.Read("1996 World Champion")));

    [Theory]
    [InlineData("0001 Sol Ring", "Sol Ring")]
    [InlineData("0002 Sol Ring", "Sol Ring")]
    [InlineData("999 Sol Ring", "Sol Ring")]
    [InlineData("1000 Sol Ring", "1000 Sol Ring")]
    public void Read_QuantityPrefix_OnlyStripsSupportedCounts(string text, string expected)
        => Assert.Equal(expected, Assert.Single(PastedCardNames.Read(text)));

    [Theory]
    [InlineData("1 Sol Ring (CMR) 472 *F*")]
    [InlineData("1 Sol Ring (CMR) A-472a *E*")]
    [InlineData("1 Sol Ring (CMR) 472 ★")]
    public void Read_FoilMarker_Removed(string text)
        => Assert.Equal("Sol Ring", Assert.Single(PastedCardNames.Read(text)));

    [Fact]
    public void Read_ParenthesesInName_Kept()
        => Assert.Equal("Erase (Not the Urza's Legacy One)",
            Assert.Single(PastedCardNames.Read("Erase (Not the Urza's Legacy One)")));

    [Fact]
    public void Read_EmptyOrNull_ReturnsEmpty()
    {
        Assert.Empty(PastedCardNames.Read(""));
        Assert.Empty(PastedCardNames.Read(null!));
    }
}
