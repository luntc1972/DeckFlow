using DeckFlow.Core.Analysis;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for pool-aware token ramp role assignment.</summary>
public sealed class CutLabTokenRampPassTests
{
    private const string FoodMaker = "When Rosie Cotton enters, create a Food token.";
    private const string ClueMaker = "When Martha Jones enters, investigate.";
    private const string BloodMaker = "When this enters, create a Blood token.";
    private const string Cabbage = "Tap two untapped Foods you control: Add one mana of any color.";
    private const string Bilbo = "If you would create a Food token, instead create a Food token and a Treasure token.";
    private const string NukaCola = "Whenever you sacrifice a Food, create a tapped Treasure token.";

    [Theory]
    [InlineData("Artifacts you control have \"{T}: Add {G}.\"", CutLabTokenRampPass.AnyArtifact)]
    [InlineData("Tokens you control have \"{T}: Add {G}.\"", CutLabTokenRampPass.AnyArtifact)]
    [InlineData("Tap an untapped artifact you control: Add {U}.", CutLabTokenRampPass.AnyArtifact)]
    [InlineData(Cabbage, TokenFamilyCatalog.Food)]
    [InlineData(Bilbo, TokenFamilyCatalog.Food)]
    [InlineData(NukaCola, TokenFamilyCatalog.Food)]
    [InlineData("If you would create a Clue, Food, or Treasure token, instead create one of each.", TokenFamilyCatalog.Clue, TokenFamilyCatalog.Food)]
    public void GetEnabledTokenFamilies_EnablerText_ReturnsExactFamilies(string text, params string[] expected)
    {
        Assert.Equal(expected.Order(), CutLabTokenRampPass.GetEnabledTokenFamilies([text]).Order());
    }

    [Theory]
    [InlineData("Creature tokens you control have \"{T}: Add {G}.\"")]
    [InlineData("Creatures you control have \"{T}: Add one mana of any color.\"")]
    [InlineData("Whenever you sacrifice a Clue or Food, Astrid Peth explores.")]
    [InlineData("Whenever you sacrifice a Clue, put a +1/+1 counter on it.")]
    [InlineData("If you would create tokens, those tokens plus an additional Food token are created instead.")]
    [InlineData("{4}, Sacrifice a Food: Destroy target artifact.")]
    [InlineData("{T}: Add {C}{C}.")]
    [InlineData("Improvise")]
    [InlineData("Metalcraft")]
    [InlineData("Affinity for artifacts")]
    [InlineData(null)]
    [InlineData("")]
    public void GetEnabledTokenFamilies_NonEnablerText_ReturnsEmpty(string? text)
    {
        Assert.Empty(CutLabTokenRampPass.GetEnabledTokenFamilies([text]));
        Assert.Empty(CutLabTokenRampPass.GetEnabledTokenFamilies([]));
    }

    [Fact]
    public void GetEnabledTokenFamilies_SeveralFoodOnlyEnablers_ReturnsFoodOnly()
    {
        Assert.Equal(new[] { TokenFamilyCatalog.Food }, CutLabTokenRampPass.GetEnabledTokenFamilies([Cabbage, Bilbo, NukaCola]));
    }

    [Theory]
    [InlineData(FoodMaker, TokenFamilyCatalog.Food)]
    [InlineData(ClueMaker, TokenFamilyCatalog.Clue)]
    [InlineData(BloodMaker, CutLabTokenRampPass.AnyArtifact)]
    [InlineData("create a Treasure token", CutLabTokenRampPass.AnyArtifact)]
    [InlineData(FoodMaker, CutLabTokenRampPass.AnyArtifact)]
    public void Apply_TokenMakerWithMatchingFamily_AddsRamp(string text, string family)
    {
        HashSet<string> enabled = [family];
        Assert.Equal(new[] { "ramp" }, CutLabTokenRampPass.Apply(enabled, text, ["other"]));
        Assert.Equal(new[] { "ramp", "draw" }, CutLabTokenRampPass.Apply(enabled, text, ["draw"]));
    }

    [Theory]
    [InlineData(ClueMaker, TokenFamilyCatalog.Food)]
    [InlineData(FoodMaker, TokenFamilyCatalog.Clue)]
    [InlineData(BloodMaker, TokenFamilyCatalog.Food)]
    [InlineData(BloodMaker, TokenFamilyCatalog.Clue, TokenFamilyCatalog.Food)]
    public void Apply_MakerFamilyNotEnabled_ReturnsRolesUnchanged(string text, params string[] families)
    {
        IReadOnlyList<string> roles = ["other"];
        Assert.Same(roles, CutLabTokenRampPass.Apply(families.ToHashSet(), text, roles));
    }

    [Fact]
    public void Apply_NonMakerText_ReturnsRolesUnchanged()
    {
        IReadOnlyList<string> roles = ["other"];
        Assert.Same(roles, CutLabTokenRampPass.Apply(new HashSet<string> { CutLabTokenRampPass.AnyArtifact }, "Destroy target creature or planeswalker. Its controller investigates.", roles));
    }

    [Fact]
    public void Apply_NoEnabledFamilies_ReturnsRolesUnchanged()
    {
        IReadOnlyList<string> roles = ["other"];
        Assert.Same(roles, CutLabTokenRampPass.Apply(new HashSet<string>(), FoodMaker, roles));
    }

    [Fact]
    public void Apply_LandRole_ReturnsRolesUnchanged()
    {
        IReadOnlyList<string> roles = ["lands"];
        Assert.Same(roles, CutLabTokenRampPass.Apply(new HashSet<string> { TokenFamilyCatalog.Food }, FoodMaker, roles));
    }

    [Fact]
    public void Apply_AlreadyRamp_DoesNotDuplicate()
    {
        IReadOnlyList<string> roles = ["ramp", "draw"];
        Assert.Same(roles, CutLabTokenRampPass.Apply(new HashSet<string> { TokenFamilyCatalog.Food }, FoodMaker, roles));
    }

    [Fact]
    public void Apply_NullOracle_ReturnsRolesUnchanged()
    {
        IReadOnlyList<string> roles = ["other"];
        Assert.Same(roles, CutLabTokenRampPass.Apply(new HashSet<string> { TokenFamilyCatalog.Food }, null, roles));
    }
}
