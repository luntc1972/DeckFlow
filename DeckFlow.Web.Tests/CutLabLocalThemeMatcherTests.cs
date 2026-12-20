using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabLocalThemeMatcherTests
{
    [Theory]
    [InlineData("historic", "Artifact Creature", null, true)]
    [InlineData("HISTORIC", "Legendary Creature", null, true)]
    [InlineData("historic", "Enchantment — Saga", null, true)]
    [InlineData("historic", "Sorcery", null, false)]
    [InlineData("legends", "Legendary Creature", null, true)]
    [InlineData("legends", "Creature", null, false)]
    [InlineData("artifacts", "Artifact Creature", null, true)]
    [InlineData("artifacts", "Creature — Artificer", null, false)]
    [InlineData("food", "Creature", "When Rosie Cotton enters, create a Food token.", true)]
    [InlineData("food", "Creature", "Draw a card. (Create a Food token.)", false)]
    [InlineData("clues", "Creature", "Investigate.", true)]
    [InlineData("clues", "Creature", "Draw a card.", false)]
    [InlineData("treasure", "Creature", "Create a Treasure token.", true)]
    [InlineData("treasure", "Creature", "Draw a card.", false)]
    [InlineData("treasures", "Creature", "Sacrifice two Treasures.", true)]
    [InlineData("treasures", "Creature", "Draw a card.", false)]
    [InlineData("tokens", "Creature", "Create a 1/1 creature token.", true)]
    [InlineData("tokens", "Creature", "Sacrifice a token.", false)]
    [InlineData("unknown", "Legendary Artifact", "Create a Food token.", false)]
    public void Matches_SlugAndCard_ReturnsExpected(string slug, string typeLine, string? text, bool expected)
    {
        Assert.Equal(expected, CutLabLocalThemeMatcher.Matches(slug, Card(typeLine, text)));
    }

    [Fact]
    public void Matches_UnknownSlug_ReturnsFalse()
    {
        Assert.False(CutLabLocalThemeMatcher.Matches("unknown", Card("Legendary Artifact", "Create a Food token.")));
    }

    [Fact]
    public void Matches_NullSemanticProfile_UsesFrontFaceTypeLineOnly()
    {
        var card = Card("Legendary Creature // Land", "Create a Food token.") with { SemanticProfile = null };
        Assert.True(CutLabLocalThemeMatcher.Matches("legends", card));
        Assert.False(CutLabLocalThemeMatcher.Matches("food", card));
        Assert.False(CutLabLocalThemeMatcher.Matches("artifacts", card with { TypeLine = "Creature // Artifact" }));
    }

    [Fact]
    public void Matches_TokenWordInLaterSentence_ReturnsFalse()
    {
        Assert.False(CutLabLocalThemeMatcher.Matches("tokens", Card("Creature", "Create a copy. Sacrifice a token.")));
    }

    [Fact]
    public void Matches_FoodSacrificePayoffThatMakesNoFood_IsFoodMember()
    {
        var card = Card("Legendary Creature", "Whenever you sacrifice a Clue or Food, Astrid Peth explores.");
        Assert.True(CutLabLocalThemeMatcher.Matches("food", card));
        Assert.True(CutLabLocalThemeMatcher.Matches("clues", card));
    }

    [Fact]
    public void Matches_AcademyManufactor_IsFoodCluesAndTreasureMember()
    {
        var card = Card("Artifact Creature", "If you would create a Clue, Food, or Treasure token, instead create one of each.");
        Assert.True(CutLabLocalThemeMatcher.Matches("food", card));
        Assert.True(CutLabLocalThemeMatcher.Matches("clues", card));
        Assert.True(CutLabLocalThemeMatcher.Matches("treasure", card));
    }

    [Fact]
    public void ImpliedThemes_FourthDoctorText_ReturnsHistoricAndFood()
    {
        var commander = Card("Legendary Creature", "Once each turn, you may play a historic land or cast a historic spell from the top of your library. When you do, create a Food token.");

        Assert.Equal(["historic", "food"], CutLabLocalThemeMatcher.ImpliedThemes([commander, commander]));
    }

    [Fact]
    public void ImpliedThemes_SarahJaneText_ReturnsHistoricAndClues()
    {
        var commander = Card("Legendary Creature", "Whenever you cast a historic spell, investigate.");

        Assert.Equal(["historic", "clues"], CutLabLocalThemeMatcher.ImpliedThemes([commander]));
    }

    [Fact]
    public void ImpliedThemes_FoodSacrificePayoffCommander_ReturnsFood()
    {
        var commander = Card("Legendary Creature", "Whenever you sacrifice a Food, draw a card.");

        Assert.Equal(["food"], CutLabLocalThemeMatcher.ImpliedThemes([commander]));
    }

    [Fact]
    public void ImpliedThemes_LegendaryTypeLineOnly_ReturnsEmpty()
    {
        Assert.Empty(CutLabLocalThemeMatcher.ImpliedThemes([Card("Legendary Artifact Creature", null)]));
    }

    [Fact]
    public void ImpliedThemes_NullSemanticProfile_ReturnsEmpty()
    {
        var commander = Card("Legendary Creature", null) with { SemanticProfile = null };

        Assert.Empty(CutLabLocalThemeMatcher.ImpliedThemes([commander]));
    }

    private static CutLabAnalyzedCard Card(string typeLine, string? text) => new("Card", 1, false, [], [])
    {
        TypeLine = typeLine,
        SemanticProfile = new CutLabSemanticProfile(null, null, typeLine, null, null, null, null, text, null),
    };
}
