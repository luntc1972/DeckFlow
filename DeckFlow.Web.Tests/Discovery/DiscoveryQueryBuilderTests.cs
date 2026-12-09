using DeckFlow.Web.Services.Discovery;
using Xunit;

namespace DeckFlow.Web.Tests.Discovery;

public sealed class DiscoveryQueryBuilderTests
{
    private static readonly DiscoveryQuery Empty = new([], null, null, null, null, null);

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
    public void Build_Always_IncludesLegalCommander()
        => Assert.Contains("legal:commander -is:extra game:paper", DiscoveryQueryBuilder.Build(Empty));
}
