using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Verifies final Cut Lab role mapping for the simulator.</summary>
public sealed class CutLabSimPlanRoleMapperTests
{
    /// <summary>Checks each mapping on the applicable front types.</summary>
    [Theory]
    [InlineData("payoffs", "Creature", false, PlanRole.Payoff, false)]
    [InlineData("payoffs", "Sorcery", false, PlanRole.None, false)]
    [InlineData("wincons", "Creature", false, PlanRole.Payoff | PlanRole.TutorCombo, false)]
    [InlineData("wincons", "Instant", true, PlanRole.TutorCombo, false)]
    [InlineData("engines", "Sorcery", false, PlanRole.Engine, false)]
    [InlineData("draw", "Artifact", false, PlanRole.Engine, false)]
    [InlineData("draw", "Sorcery", false, PlanRole.None, false)]
    [InlineData("tutor", "Sorcery", false, PlanRole.TutorCombo, false)]
    [InlineData("interaction-targeted", "Instant", true, PlanRole.None, true)]
    [InlineData("interaction-targeted", "Creature", false, PlanRole.Interaction, false)]
    [InlineData("interaction-targeted", "Creature", true, PlanRole.Interaction, true)]
    [InlineData("interaction-mass", "Instant", true, PlanRole.None, true)]
    [InlineData("interaction-mass", "Creature", false, PlanRole.Interaction, false)]
    [InlineData("interaction-mass", "Creature", true, PlanRole.Interaction, true)]
    [InlineData("protection", "Instant", true, PlanRole.None, true)]
    [InlineData("protection", "Creature", false, PlanRole.Interaction, false)]
    [InlineData("protection", "Creature", true, PlanRole.Interaction, true)]
    [InlineData("ramp", "Creature", false, PlanRole.None, false)]
    [InlineData("lands", "Land", false, PlanRole.None, false)]
    [InlineData("recursion", "Creature", false, PlanRole.None, false)]
    [InlineData("stax", "Creature", false, PlanRole.None, false)]
    [InlineData("enablers", "Creature", false, PlanRole.None, false)]
    [InlineData("other", "Creature", false, PlanRole.None, false)]
    [InlineData(null, "Creature", false, PlanRole.None, false)]
    [InlineData("payoffs", "Sorcery // Creature", false, PlanRole.None, false)]
    public void Map_RoleFrontTypeAndSpeed_ReturnsExpectedFlags(
        string? key, string typeLine, bool isInstantSpeed, PlanRole expectedRoles, bool expectedInteractionSpell)
    {
        Assert.Equal((expectedRoles, expectedInteractionSpell),
            CutLabSimPlanRoleMapper.Map(key is null ? [] : [key], typeLine, isInstantSpeed));
    }

    /// <summary>Counterspell qualifies as interaction from its final role and instant speed.</summary>
    [Fact]
    public void Map_CounterspellInteractionTargeted_IsInteractionSpellInEveryMode()
    {
        const string counterspellTypeLine = "Instant";
        Assert.True(CutLabSimPlanRoleMapper.Map(["interaction-targeted"], counterspellTypeLine, isInstantSpeed: true).IsInteractionSpell);
    }

    /// <summary>Multiple matching role keys contribute all applicable flags.</summary>
    [Fact]
    public void Map_MultipleRoles_CombinesFlags()
    {
        Assert.Equal((PlanRole.Payoff | PlanRole.Engine | PlanRole.TutorCombo | PlanRole.Interaction, false),
            CutLabSimPlanRoleMapper.Map(["payoffs", "engines", "tutor", "protection"], "Creature", isInstantSpeed: false));
    }
}
