using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabThemeEvidenceTests
{
    [Fact]
    public void ThinCheckedThemeDeckCount_OneCheckedBelowSample_ReturnsItsDeckCount()
    {
        int count = CutLabThemeEvidence.MinThemeDeckSample - 1;

        Assert.Equal(count, CutLabThemeEvidence.ThinCheckedThemeDeckCount(
            ["goblins"], [Theme("goblins", count)]));
    }

    [Fact]
    public void ThinCheckedThemeDeckCount_TwoBelowSample_ReturnsSmallest()
    {
        Assert.Equal(1, CutLabThemeEvidence.ThinCheckedThemeDeckCount(
            ["goblins", "tokens"], [Theme("goblins", 2), Theme("tokens", 1)]));
    }

    [Fact]
    public void ThinCheckedThemeDeckCount_AllAtOrAboveSample_ReturnsNull()
    {
        Assert.Null(CutLabThemeEvidence.ThinCheckedThemeDeckCount(
            ["goblins", "tokens"],
            [Theme("goblins", CutLabThemeEvidence.MinThemeDeckSample),
             Theme("tokens", CutLabThemeEvidence.MinThemeDeckSample + 1), Theme("unchecked", 1)]));
    }

    [Fact]
    public void ThinCheckedThemeDeckCount_CheckedSlugNotInKnownThemes_Ignored()
    {
        Assert.Null(CutLabThemeEvidence.ThinCheckedThemeDeckCount(
            ["unknown"], [Theme("goblins", 1)]));
    }

    [Fact]
    public void ThinCheckedThemeDeckCount_SlugCaseDiffers_Matches()
    {
        Assert.Equal(2, CutLabThemeEvidence.ThinCheckedThemeDeckCount(
            ["GOBLINS"], [Theme("goblins", 2)]));
    }

    private static CutLabCommanderTheme Theme(string slug, int deckCount) =>
        new() { Slug = slug, DeckCount = deckCount };
}
