using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Tests.Knowledge;

public sealed class NonDeckCardRulesTests
{
    [Theory]
    [InlineData("art_series", "Artifact", true)]
    [InlineData("ART_SERIES", "Artifact", true)]
    [InlineData("normal", "tOkEn", true)]
    [InlineData("normal", "To\u212Aen", false)]
    [InlineData(null, "Tokenize", false)]
    [InlineData("normal", "Artifact—Token", false)]
    public void ListedTypes_UseExactTypeWordsAndIgnoreLayoutCase(string? layout, string listedType, bool expected)
    {
        Assert.Equal(expected, NonDeckCardRules.IsNonDeck(layout, [listedType], exactLayoutCase: false));
    }

    [Theory]
    [InlineData("art_series", null, true)]
    [InlineData("ART_SERIES", null, false)]
    [InlineData("transform", "Artifact—tOkEn", true)]
    [InlineData("transform", "(Token)", true)]
    [InlineData("transform", "To\u212Aen", true)]
    [InlineData("transform", "Tokenize", false)]
    [InlineData("transform", "Not_Token", false)]
    [InlineData("transform", "Not\u200DToken", false)]
    public void TypeLines_MatchWholeWordsOnFacesAndRespectLayoutCase(string layout, string? faceTypeLine, bool expected)
    {
        string?[] typeLines = ["Artifact", null, faceTypeLine];
        var typeWords = typeLines.SelectMany(NonDeckCardRules.GetTypeWords);

        Assert.Equal(expected, NonDeckCardRules.IsNonDeck(layout, typeWords, exactLayoutCase: true));
    }
}
