using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabRoleOverridePlanRolesTests
{
    [Theory]
    [InlineData("Creature", "", PlanRole.None, false, "payoffs", "", "", PlanRole.Payoff, false)]
    [InlineData("Instant", "", PlanRole.None, false, "interaction-targeted", "", "", PlanRole.None, true)]
    [InlineData("Enchantment", "Whenever you cast a spell, draw a card.", PlanRole.Engine, false, "", "engines", "draw", PlanRole.None, false)]
    [InlineData("Creature", "", PlanRole.Payoff | PlanRole.Engine, true, "ramp", "", "", PlanRole.Payoff | PlanRole.Engine, true)]
    [InlineData("Creature", "", PlanRole.TutorCombo, false, "engines", "", "", PlanRole.TutorCombo | PlanRole.Engine, false)]
    public void Apply_RoleOverride_UpdatesOnlyTouchedFlags(string typeLine, string oracleText, PlanRole initial, bool interaction,
        string added, string removed, string removedAlso, PlanRole expected, bool expectedInteraction)
    {
        var fact = new CardFact { Name = "Test card", Quantity = 1, TypeLine = typeLine, OracleText = oracleText };
        var spell = new SpellRequirement { Name = fact.Name, ManaValue = 2, Pips = new Dictionary<ManaColor, int>(), PlanRoles = initial, IsInteractionSpell = interaction };
        var roleOverride = new CutLabRoleOverride
        {
            Name = fact.Name,
            Added = string.IsNullOrEmpty(added) ? [] : [added],
            Removed = new[] { removed, removedAlso }.Where(role => role.Length > 0).ToArray(),
        };

        SpellRequirement result = CutLabRoleOverridePlanRoles.Apply(spell, fact, ManabaseMode.Focused, roleOverride, []);

        Assert.Equal(expected, result.PlanRoles);
        Assert.Equal(expectedInteraction, result.IsInteractionSpell);
        Assert.Equal(spell.Name, result.Name);
        Assert.Equal(spell.ManaValue, result.ManaValue);
        Assert.Same(spell.Pips, result.Pips);
    }

    /// <summary>Uses tag-derived draw for Engine recalculation only on a permanent front.</summary>
    [Theory]
    [InlineData("Artifact", PlanRole.Engine)]
    [InlineData("Sorcery", PlanRole.None)]
    public void Apply_RecalculatingEngineWithDrawTag_RequiresPermanentFront(string typeLine, PlanRole expected)
    {
        var fact = new CardFact { Name = "Test card", TypeLine = typeLine, Quantity = 1 };
        var spell = new SpellRequirement { Name = fact.Name, ManaValue = 2, Pips = new Dictionary<ManaColor, int>() };
        var roleOverride = new CutLabRoleOverride { Name = fact.Name, Removed = ["engines"] };

        SpellRequirement result = CutLabRoleOverridePlanRoles.Apply(spell, fact, ManabaseMode.Focused, roleOverride, ["draw"]);

        Assert.Equal(expected, result.PlanRoles);
    }

    /// <summary>Keeps interaction while a tag-derived protection role remains effective.</summary>
    [Fact]
    public void Apply_RemovingHandInteractionWithTagProtection_KeepsInteraction()
    {
        var fact = new CardFact
        {
            Name = "Test card",
            TypeLine = "Artifact",
            Quantity = 1,
            OracleText = "{T}: Destroy target creature.",
        };
        var spell = new SpellRequirement
        {
            Name = fact.Name,
            ManaValue = 2,
            Pips = new Dictionary<ManaColor, int>(),
            PlanRoles = PlanRole.Interaction,
            IsInteractionSpell = true,
        };
        var roleOverride = new CutLabRoleOverride { Name = fact.Name, Removed = ["interaction-targeted"] };

        SpellRequirement result = CutLabRoleOverridePlanRoles.Apply(spell, fact, ManabaseMode.Focused, roleOverride, ["protection"]);

        Assert.Equal(PlanRole.Interaction, result.PlanRoles);
        Assert.True(result.IsInteractionSpell);
    }
}
