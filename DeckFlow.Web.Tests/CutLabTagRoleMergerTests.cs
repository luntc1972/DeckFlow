using DeckFlow.Core.CutLab;
using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabTagRoleMergerTests
{
    [Fact]
    public void Merge_AddsEligibleRoleMissingFromHand()
    {
        var (roles, tagSourced) = CutLabTagRoleMerger.Merge(["engines"], ["draw"]);

        Assert.Equal(["draw", "engines"], roles);
        Assert.Equal(["draw"], tagSourced);
    }

    [Fact]
    public void Merge_IgnoresIneligibleIndexRoles()
    {
        IReadOnlyList<string> handRoles = ["engines", "draw"];
        var (roles, tagSourced) = CutLabTagRoleMerger.Merge(handRoles, ["ramp", "tutor", "interaction-targeted"]);

        Assert.Same(handRoles, roles);
        Assert.Empty(tagSourced);
    }

    [Fact]
    public void Merge_NeverRemovesHandRole()
    {
        var (roles, tagSourced) = CutLabTagRoleMerger.Merge(["ramp"], []);

        Assert.Equal(["ramp"], roles);
        Assert.Empty(tagSourced);
    }

    [Fact]
    public void Merge_RoleAlreadyFromHand_NotTagSourced()
    {
        var (roles, tagSourced) = CutLabTagRoleMerger.Merge(["draw"], ["draw"]);

        Assert.Equal(["draw"], roles);
        Assert.Empty(tagSourced);
    }

    [Fact]
    public void Merge_TargetedHand_AddsMass()
    {
        var (roles, tagSourced) = CutLabTagRoleMerger.Merge(["interaction-targeted"], ["interaction-mass"]);

        Assert.Equal(["interaction-targeted", "interaction-mass"], roles);
        Assert.Equal(["interaction-mass"], tagSourced);
    }

    [Fact]
    public void Merge_OtherOnly_DropsOther()
    {
        var (roles, tagSourced) = CutLabTagRoleMerger.Merge(["other"], ["protection"]);

        Assert.Equal(["protection"], roles);
        Assert.Equal(["protection"], tagSourced);
    }

    [Fact]
    public void Merge_MultipleEligibleRoles_UsesCanonicalOrder()
    {
        var (roles, tagSourced) = CutLabTagRoleMerger.Merge(
            ["other"], ["recursion", "protection", "interaction-mass", "draw", "draw"]);

        Assert.Equal(["draw", "interaction-mass", "protection", "recursion"], roles);
        Assert.Equal(roles, tagSourced);
    }

    [Fact]
    public void TagSourcedAfterOverride_RemovedRole_Unmarked()
    {
        Assert.Equal(["draw"], CutLabTagRoleMerger.TagSourcedAfterOverride(
            ["draw", "protection"], ["draw"], new CutLabRoleOverride { Removed = ["protection"] }));
    }

    [Fact]
    public void TagSourcedAfterOverride_ReAddedRole_Unmarked()
    {
        Assert.Equal(["draw"], CutLabTagRoleMerger.TagSourcedAfterOverride(
            ["draw", "protection"], ["draw", "protection"], new CutLabRoleOverride { Added = ["protection"] }));
    }

    [Theory]
    [InlineData("bad-id")]
    [InlineData(null)]
    public void LookupIndexRoles_BadOrNullOracleId_ReturnsEmpty(string? oracleId)
    {
        Assert.Empty(CutLabTagRoleMerger.LookupIndexRoles(new UnexpectedLookupProvider(), oracleId));
    }

    private sealed class UnexpectedLookupProvider : IOracleTagRoleIndexProvider
    {
        public OracleTagRoleIndexLoadStatus LoadStatus => OracleTagRoleIndexLoadStatus.Loaded;
        public OracleTagRoleIndex? Index => null;

        public IReadOnlyList<string> GetRoles(Guid oracleId) =>
            throw new InvalidOperationException("An invalid oracle ID must not reach the provider.");
    }
}
