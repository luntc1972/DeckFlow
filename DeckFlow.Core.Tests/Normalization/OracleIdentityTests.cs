using DeckFlow.Core.Normalization;
using Xunit;

namespace DeckFlow.Core.Tests.Normalization;

public sealed class OracleIdentityTests
{
    [Fact]
    public void Aliases_SplitName_ContainsFullAndEachSegment()
    {
        var aliases = OracleIdentity.Aliases("Fire // Ice");

        // The existing normalizer reduces the full split name to its first face.
        Assert.True(aliases.SetEquals([CardNormalizer.Normalize("fire // ice"), "fire", "ice"]));
        Assert.Contains(CardNormalizer.Normalize("fire // ice"), aliases);
        Assert.Contains("fire", aliases);
        Assert.Contains("ice", aliases);
    }

    [Fact]
    public void Aliases_FaceNames_Included()
    {
        var aliases = OracleIdentity.Aliases("Delver of Secrets", ["Delver of Secrets", "Insectile Aberration"]);

        Assert.Contains("delver of secrets", aliases);
        Assert.Contains("insectile aberration", aliases);
    }

    [Fact]
    public void Aliases_CaseAndPunctuation_Equal()
    {
        Assert.True(OracleIdentity.Aliases("URZA, LORD HIGH ARTIFICER")
            .SetEquals(OracleIdentity.Aliases("Urza Lord High Artificer")));
    }

    [Fact]
    public void DedupeKey_WithOracleId_UsesOracleId()
    {
        Assert.Equal("oracle:abc", OracleIdentity.DedupeKey("abc", "Fire // Ice"));
    }

    [Fact]
    public void DedupeKey_NoOracleId_UsesNormalizedName()
    {
        Assert.Equal("name:" + CardNormalizer.Normalize("Fire // Ice"), OracleIdentity.DedupeKey(null, "Fire // Ice"));
    }
}
