using DeckFlow.Core.Analysis;

namespace DeckFlow.Core.Tests;

/// <summary>Verifies the shared token-maker vocabulary.</summary>
public sealed class TokenFamilyCatalogTests
{
    [Theory]
    [InlineData("+2: Create a Food token.", "food")]
    [InlineData("When Rosie Cotton enters, create a Food token.", "food")]
    [InlineData("When you do, create a Food token.", "food")]
    [InlineData("If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.", "food")]
    [InlineData("When Martha Jones enters, investigate. (Create a Clue token. It's an artifact with \"{2}, Sacrifice this token: Draw a card.\")", "clue")]
    [InlineData("Whenever another nontoken creature you control enters, investigate. (Create a Clue token. It's an artifact with \"{2}, Sacrifice this token: Draw a card.\")", "clue")]
    [InlineData("Investigate that many times.", "clue")]
    [InlineData("Investigate X times, where X is the number of creatures you control.", "clue")]
    [InlineData("Create your choice of a Clue token, a Food token, or a Treasure token.", "clue,food,treasure")]
    [InlineData("When this enters, create a Blood token.", "other-artifact")]
    [InlineData("Create a Powerstone token.", "other-artifact")]
    [InlineData("Create a tapped Treasure token.", "treasure")]
    [InlineData("Whenever you sacrifice a Food, create a tapped Treasure token.", "treasure")]
    [InlineData("If you would create a Food token, instead create a Food token and a Treasure token.", "food,treasure")]
    [InlineData("Whenever an opponent casts a noncreature spell, you create a Food token.", "food")]
    public void GetMadeTokenFamilies_OracleText_ReturnsExpectedFamilies(string oracleText, string expected)
    {
        Assert.True(TokenFamilyCatalog.GetMadeTokenFamilies(oracleText).SetEquals(expected.Split(',')));
    }

    [Theory]
    [InlineData("If you would create a Clue, Food, or Treasure token, instead create one of each.")]
    [InlineData("Destroy target creature or planeswalker. Its controller investigates. (Create a Clue token. It's an artifact with \"{2}, Sacrifice this token: Draw a card.\")")]
    [InlineData("When Urza enters, create a 0/0 colorless Construct artifact creature token with \"This token gets +1/+1 for each artifact you control.\"")]
    [InlineData("At the beginning of your upkeep, create a token that's a copy of enchanted artifact.")]
    [InlineData("Gift a Treasure (You may promise an opponent a gift as you cast this spell. If you do, they create a Treasure token before its other effects.)")]
    [InlineData("Whenever you sacrifice a Clue or Food, Astrid Peth explores.")]
    [InlineData("Draw a card.")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Create a 1/1 Soldier creature token. Sacrifice a Food: Draw a card.")]
    [InlineData("Create a 1/1 Soldier creature token, then sacrifice a Food token.")]
    [InlineData("Create a 1/1 Soldier creature token and sacrifice a Food token.")]
    public void GetMadeTokenFamilies_NonMakerText_ReturnsEmpty(string? oracleText)
    {
        Assert.Empty(TokenFamilyCatalog.GetMadeTokenFamilies(oracleText));
    }

    [Theory]
    [InlineData("Create a Soldier creature token and an opponent sacrifices a Food token.")]
    [InlineData("Create a Soldier creature token and a player sacrifices a Treasure token.")]
    public void GetMadeTokenFamilies_NewSubjectAfterAnd_ReturnsEmpty(string oracleText)
    {
        Assert.Empty(TokenFamilyCatalog.GetMadeTokenFamilies(oracleText));
    }

    [Theory]
    [InlineData("Whenever you create one or more Treasure tokens, draw a card.")]
    [InlineData("Whenever during your turn you create a Food token, draw a card.")]
    public void GetMadeTokenFamilies_CreateInTriggerCondition_ReturnsEmpty(string oracleText)
    {
        Assert.Empty(TokenFamilyCatalog.GetMadeTokenFamilies(oracleText));
    }

    [Theory]
    [InlineData("Create a Food token and a Treasure token.", "food,treasure")]
    [InlineData("Whenever you create a Food token, create a Treasure token.", "treasure")]
    public void GetMadeTokenFamilies_RealMakerClause_ReturnsMadeFamilies(string oracleText, string expected)
    {
        Assert.True(TokenFamilyCatalog.GetMadeTokenFamilies(oracleText).SetEquals(expected.Split(',')));
    }

    [Fact]
    public void MakesToken_FamilyNotMade_ReturnsFalse()
    {
        Assert.False(TokenFamilyCatalog.MakesToken("Create a Food token.", "clue"));
    }

    [Fact]
    public void MakesToken_UnknownFamilyKey_ReturnsFalse()
    {
        Assert.False(TokenFamilyCatalog.MakesToken("Create a Food token.", "unknown"));
    }
}
