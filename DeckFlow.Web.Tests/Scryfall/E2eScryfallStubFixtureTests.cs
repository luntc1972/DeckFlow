using System.Text.Json;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall.E2eStub;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class E2eScryfallStubFixtureTests
{
    [Fact]
    public void LoadFixtureCards_EmbeddedFixtures_ContainExactlyTheSixFixtureCards()
    {
        string[] expected = ["Krenko, Mob Boss", "Mana Crypt", "Mountain", "Sol Ring", "Counterspell", "Seven Dwarves"];
        Assert.Equal(expected.OrderBy(name => name, StringComparer.OrdinalIgnoreCase),
            E2eScryfallStubHandler.LoadFixtureCards().Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Krenko, Mob Boss")]
    [InlineData("Mana Crypt")]
    [InlineData("Mountain")]
    [InlineData("Sol Ring")]
    [InlineData("Counterspell")]
    [InlineData("Seven Dwarves")]
    public void CreateFacts_EveryFixtureCard_ReturnsNonNullFacts(string name)
    {
        Assert.NotNull(GetFacts(name));
    }

    [Fact]
    public void CreateFacts_ManaCrypt_IsBanned() => Assert.True(GetFacts("Mana Crypt").IsBanned);

    [Fact]
    public void CreateFacts_Counterspell_ColorIdentityIsBlue() =>
        Assert.Equal(new[] { "U" }, GetFacts("Counterspell").ColorIdentity);

    [Fact]
    public void CreateFacts_KrenkoMobBoss_ColorIdentityIsRed() =>
        Assert.Equal(new[] { "R" }, GetFacts("Krenko, Mob Boss").ColorIdentity);

    [Theory]
    [InlineData("Seven Dwarves", 7, false)]
    [InlineData("Seven Dwarves", 8, true)]
    [InlineData("Sol Ring", 1, false)]
    [InlineData("Sol Ring", 2, true)]
    [InlineData("Mountain", 98, false)]
    [InlineData("Mountain", 1000, false)]
    [InlineData("Mana Crypt", 1, false)]
    public void ExceedsCopyLimit_FixtureCopyLimits_MatchFindingsDeckBoundaries(string name, int quantity, bool expected)
    {
        var facts = GetFacts(name);
        Assert.Equal(expected, facts.ExceedsCopyLimit(quantity));
    }

    [Fact]
    public void MaxCopies_SevenDwarves_IsSeven()
    {
        Assert.Equal(7, GetFacts("Seven Dwarves").MaxCopies);
    }

    [Fact]
    public void CopyLimits_Mountain_IsSingletonExemptWithoutMaximum()
    {
        var facts = GetFacts("Mountain");
        Assert.True(facts.IsSingletonExempt);
        Assert.Null(facts.MaxCopies);
    }

    private static ModularCardLegalityFacts GetFacts(string name)
    {
        var card = E2eScryfallStubHandler.LoadFixtureCards()[name]
            .Deserialize<ScryfallCard>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(card);
        var facts = ModularCardLegalityRules.CreateFacts(card.Name, card.TypeLine, [card.OracleText], card.ColorIdentity, card.Legalities);
        Assert.NotNull(facts);
        return facts;
    }
}
