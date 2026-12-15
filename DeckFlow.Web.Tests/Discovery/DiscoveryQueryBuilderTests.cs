using DeckFlow.Core.Commander;
using DeckFlow.Web.Services.Discovery;
using Xunit;

namespace DeckFlow.Web.Tests.Discovery;

public sealed class DiscoveryQueryBuilderTests
{
    private static readonly DiscoveryQuery Empty = new([], null, null, null, null, null);

    [Fact]
    public void IncludesLands_WithExpressionChangingTypeLineToLand_ReturnsTrue()
    {
        var original = new DiscoveryQuery([], null, null, null, "Artifact", null);

        var updated = original with { TypeLine = "land" };

        Assert.False(original.IncludesLands);
        Assert.True(updated.IncludesLands);
    }

    [Theory]
    [InlineData("draw", "scryfall-otag:draw")]
    [InlineData("interaction-targeted", "scryfall-otag:(removal or counterspell)")]
    [InlineData("engines", null)]
    public void EvidenceTag_PreservesEvidence(string role, string? expected)
        => Assert.Equal(expected, DiscoveryQueryBuilder.EvidenceTag(role));

    [Fact]
    public void Build_PartnerIdentity_EmitsIdLessOrEqual()
        => Assert.Contains("id<=wug", DiscoveryQueryBuilder.Build(Empty with { ColorIdentity = ["W", "U", "G"] }));

    [Fact]
    public void Build_ColorlessIdentity_EmitsIdC()
        => Assert.Contains("id:c", DiscoveryQueryBuilder.Build(Empty));

    [Fact]
    public void Build_OracleTextWithOperators_IsSingleQuotedPhrase()
        => Assert.Contains("o:\"draw or -x\"", DiscoveryQueryBuilder.Build(Empty with { OracleText = "draw or -x" }));

    [Fact]
    public void Build_OracleTextWithQuote_Throws()
        => Assert.Throws<ArgumentException>(() => DiscoveryQueryBuilder.Build(Empty with { OracleText = "draw\"" }));

    [Fact]
    public void Build_TypeWithSpace_Throws()
        => Assert.Throws<ArgumentException>(() => DiscoveryQueryBuilder.Build(Empty with { TypeLine = "legendary creature" }));

    [Fact]
    public void Build_RoleWithoutTag_OmitsRoleClause()
        => Assert.Equal(DiscoveryQueryBuilder.Build(Empty), DiscoveryQueryBuilder.Build(Empty with { RoleKey = "engines" }));

    [Fact]
    public void Build_ManaBounds_EmitsMv()
    {
        var query = DiscoveryQueryBuilder.Build(Empty with { MinManaValue = 1.5, MaxManaValue = 3 });
        Assert.Contains("mv>=1.5", query);
        Assert.Contains("mv<=3", query);
    }

    [Fact]
    public void Build_EmbeddedUnbanOverrides_ExpandsCommanderClause()
    {
        var query = DiscoveryQueryBuilder.Build(new DiscoveryQuery(["B"], "draw", 1.5, 8, "Creature", "draw"));

        Assert.Equal(
            """(legal:commander or !"Griselbrand" or !"Sylvan Primordial") -is:extra game:paper id<=b mv>=1.5 mv<=8 t:Creature (-t:land or is:mdfc or is:transform) o:"draw" otag:draw""",
            query);
    }

    [Fact]
    public void Build_UnbanOverrideWithQuoteAndBackslash_EscapesExactNameClause()
    {
        using var stream = new MemoryStream("""
            {
                "schemaVersion": 1,
                "rulesetId": "discovery-test",
                "effectiveDate": "2026-12-14",
                "sourceLinks": ["https://example.com/commander"],
                "namedBans": [],
                "companionOnly": [],
                "unbanOverrides": [{ "name": "Test \"Quote\" \\ Card", "effectiveDate": "2026-12-14" }]
            }
            """u8.ToArray());

        Assert.StartsWith(
            """(legal:commander or !"Test \"Quote\" \\ Card") -is:extra game:paper""",
            DiscoveryQueryBuilder.Build(Empty, CommanderBanRuleset.Load(stream)));
    }

    [Fact]
    public void Build_NoUnbanOverrides_UsesPlainLegalCommanderClause()
    {
        using var stream = new MemoryStream("""
            {
                "schemaVersion": 1,
                "rulesetId": "discovery-test",
                "effectiveDate": "2026-12-14",
                "sourceLinks": ["https://example.com/commander"],
                "namedBans": [],
                "companionOnly": [],
                "unbanOverrides": []
            }
            """u8.ToArray());

        Assert.StartsWith("legal:commander -is:extra game:paper", DiscoveryQueryBuilder.Build(Empty, CommanderBanRuleset.Load(stream)));
    }

    [Fact]
    public void Build_NoTypeLine_ExcludesLandsKeepingMdfc()
        => Assert.Contains("(-t:land or is:mdfc or is:transform)", DiscoveryQueryBuilder.Build(Empty));

    [Fact]
    public void Build_TypeLineArtifact_ExcludesLands()
    {
        var query = DiscoveryQueryBuilder.Build(Empty with { TypeLine = "Artifact" });
        Assert.Contains("t:Artifact (-t:land or is:mdfc or is:transform)", query);
    }

    [Theory]
    [InlineData("Land")]
    [InlineData("land")]
    public void Build_TypeLineLand_DoesNotExcludeLands(string typeLine)
    {
        var query = DiscoveryQueryBuilder.Build(Empty with { TypeLine = typeLine });
        Assert.Contains("t:" + typeLine, query);
        Assert.DoesNotContain("-t:land", query);
    }
}
