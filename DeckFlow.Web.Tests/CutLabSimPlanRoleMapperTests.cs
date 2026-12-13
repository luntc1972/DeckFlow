using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Verifies final Cut Lab role mapping for the simulator.</summary>
public sealed class CutLabSimPlanRoleMapperTests
{
    /// <summary>Checks each mapping on the applicable front types.</summary>
    [Theory]
    [InlineData("payoffs", "Creature", PlanRole.Payoff, false)]
    [InlineData("payoffs", "Sorcery", PlanRole.None, false)]
    [InlineData("wincons", "Creature", PlanRole.Payoff | PlanRole.TutorCombo, false)]
    [InlineData("wincons", "Instant", PlanRole.TutorCombo, false)]
    [InlineData("engines", "Sorcery", PlanRole.Engine, false)]
    [InlineData("draw", "Artifact", PlanRole.Engine, false)]
    [InlineData("draw", "Sorcery", PlanRole.None, false)]
    [InlineData("tutor", "Sorcery", PlanRole.TutorCombo, false)]
    [InlineData("interaction-targeted", "Instant", PlanRole.None, true)]
    [InlineData("interaction-targeted", "Creature", PlanRole.Interaction, true)]
    [InlineData("interaction-mass", "Instant", PlanRole.None, true)]
    [InlineData("interaction-mass", "Creature", PlanRole.Interaction, true)]
    [InlineData("protection", "Instant", PlanRole.None, true)]
    [InlineData("protection", "Creature", PlanRole.Interaction, true)]
    [InlineData("ramp", "Creature", PlanRole.None, false)]
    [InlineData("lands", "Land", PlanRole.None, false)]
    [InlineData("recursion", "Creature", PlanRole.None, false)]
    [InlineData("stax", "Creature", PlanRole.None, false)]
    [InlineData("enablers", "Creature", PlanRole.None, false)]
    [InlineData("other", "Creature", PlanRole.None, false)]
    [InlineData(null, "Creature", PlanRole.None, false)]
    [InlineData("payoffs", "Sorcery // Creature", PlanRole.None, false)]
    public void Map_RoleAndFrontType_ReturnsExpectedFlags(
        string? key, string typeLine, PlanRole expectedRoles, bool expectedInteractionSpell)
    {
        Assert.Equal((expectedRoles, expectedInteractionSpell),
            CutLabSimPlanRoleMapper.Map(key is null ? [] : [key], typeLine));
    }

    /// <summary>Counterspell qualifies as interaction from its final role alone.</summary>
    [Fact]
    public void Map_CounterspellInteractionTargeted_IsInteractionSpellInEveryMode()
    {
        const string counterspellTypeLine = "Instant";
        Assert.True(CutLabSimPlanRoleMapper.Map(["interaction-targeted"], counterspellTypeLine).IsInteractionSpell);
    }

    /// <summary>Multiple matching role keys contribute all applicable flags.</summary>
    [Fact]
    public void Map_MultipleRoles_CombinesFlags()
    {
        Assert.Equal((PlanRole.Payoff | PlanRole.Engine | PlanRole.TutorCombo | PlanRole.Interaction, true),
            CutLabSimPlanRoleMapper.Map(["payoffs", "engines", "tutor", "protection"], "Creature"));
    }
}
