using DeckFlow.Core.Commander;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Web.Tests.TestDoubles;
using Xunit;

namespace DeckFlow.Web.Tests.Discovery;

public sealed class DiscoveryQueryBuilderTests
{
    private static readonly CommanderBanRuleset EmbeddedBans = CommanderRuleset.LoadEmbedded().BanRuleset;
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
        => Assert.Contains("id<=wug", DiscoveryQueryBuilder.Build(Empty with { ColorIdentity = ["W", "U", "G"] }, EmbeddedBans));

    [Fact]
    public void Build_ColorlessIdentity_EmitsIdC()
        => Assert.Contains("id:c", DiscoveryQueryBuilder.Build(Empty, EmbeddedBans));

    [Fact]
    public void Build_OracleTextWithOperators_IsSingleQuotedPhrase()
        => Assert.Contains("o:\"draw or -x\"", DiscoveryQueryBuilder.Build(Empty with { OracleText = "draw or -x" }, EmbeddedBans));

    [Fact]
    public void Build_OracleTextWithQuote_Throws()
        => Assert.Throws<ArgumentException>(() => DiscoveryQueryBuilder.Build(Empty with { OracleText = "draw\"" }, EmbeddedBans));

    [Fact]
    public void Build_TypeWithSpace_Throws()
        => Assert.Throws<ArgumentException>(() => DiscoveryQueryBuilder.Build(Empty with { TypeLine = "legendary creature" }, EmbeddedBans));

    [Fact]
    public void Build_RoleWithoutTag_OmitsRoleClause()
        => Assert.Equal(DiscoveryQueryBuilder.Build(Empty, EmbeddedBans), DiscoveryQueryBuilder.Build(Empty with { RoleKey = "engines" }, EmbeddedBans));

    [Fact]
    public void Build_ManaBounds_EmitsMv()
    {
        var query = DiscoveryQueryBuilder.Build(Empty with { MinManaValue = 1.5, MaxManaValue = 3 }, EmbeddedBans);
        Assert.Contains("mv>=1.5", query);
        Assert.Contains("mv<=3", query);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CommanderPoolClauses_AreTheStartOfBuild(bool colored, bool withUnbans)
    {
        string[] colors = colored ? ["W", "U"] : [];
        var bans = withUnbans ? EmbeddedBans : TestCommanderRulesets.Load("discovery-test");
        var query = Empty with { ColorIdentity = colors };

        var pool = DiscoveryQueryBuilder.CommanderPoolClauses(colors, bans);
        var legality = withUnbans
            ? """(legal:commander or !"Griselbrand" or !"Sylvan Primordial")"""
            : "legal:commander";
        var identity = colored ? "id<=wu" : "id:c";

        Assert.Equal($"{legality} -is:extra game:paper {identity}", pool);
        Assert.StartsWith(pool + " ", DiscoveryQueryBuilder.Build(query, bans));
    }

    [Fact]
    public void Build_EmbeddedUnbanOverrides_ExpandsCommanderClause()
    {
        var query = DiscoveryQueryBuilder.Build(new DiscoveryQuery(["B"], "draw", 1.5, 8, "Creature", "draw"), EmbeddedBans);

        Assert.Equal(
            """(legal:commander or !"Griselbrand" or !"Sylvan Primordial") -is:extra game:paper id<=b mv>=1.5 mv<=8 t:Creature (-t:land or is:mdfc or is:transform) o:"draw" otag:draw""",
            query);
    }

    [Fact]
    public void Build_UnbanOverrideWithQuoteAndBackslash_EscapesExactNameClause()
    {
        var ruleset = TestCommanderRulesets.Load("discovery-test", unbanOverrides: ["Test \"Quote\" \\ Card"]);

        Assert.StartsWith(
            """(legal:commander or !"Test \"Quote\" \\ Card") -is:extra game:paper""",
            DiscoveryQueryBuilder.Build(Empty, ruleset));
    }

    [Fact]
    public void Build_NoUnbanOverrides_UsesPlainLegalCommanderClause()
    {
        var ruleset = TestCommanderRulesets.Load("discovery-test");

        Assert.StartsWith("legal:commander -is:extra game:paper", DiscoveryQueryBuilder.Build(Empty, ruleset));
    }

    [Fact]
    public void Build_NoTypeLine_ExcludesLandsKeepingMdfc()
        => Assert.Contains("(-t:land or is:mdfc or is:transform)", DiscoveryQueryBuilder.Build(Empty, EmbeddedBans));

    [Fact]
    public void Build_TypeLineArtifact_ExcludesLands()
    {
        var query = DiscoveryQueryBuilder.Build(Empty with { TypeLine = "Artifact" }, EmbeddedBans);
        Assert.Contains("t:Artifact (-t:land or is:mdfc or is:transform)", query);
    }

    [Theory]
    [InlineData("Land")]
    [InlineData("land")]
    public void Build_TypeLineLand_DoesNotExcludeLands(string typeLine)
    {
        var query = DiscoveryQueryBuilder.Build(Empty with { TypeLine = typeLine }, EmbeddedBans);
        Assert.Contains("t:" + typeLine, query);
        Assert.DoesNotContain("-t:land", query);
    }
}
