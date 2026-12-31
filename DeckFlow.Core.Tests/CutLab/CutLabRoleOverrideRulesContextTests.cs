using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.CutLab;

/// <summary>Tests applying sanitized role overrides to an existing analysis.</summary>
public sealed class CutLabRoleOverrideRulesContextTests
{
    private const string Spell = "Fixture Spell";

    /// <summary>Applies valid roles, rejects conflicting roles, and preserves the context on a no-op.</summary>
    [Fact]
    public void ApplyToContext_MixedOverrides_AppliesValidRolesAndPreservesNoOpContext()
    {
        var context = CreateContext();
        CutLabPoolCard[] pool = [new() { Name = Spell }];
        string[] commanders = ["Fixture Commander"];
        var commanderOverride = new CutLabRoleOverride { Name = commanders[0], Added = ["ramp"] };
        CutLabRoleOverride[] overrides =
        [
            commanderOverride,
            new() { Name = Spell, Added = ["ramp", "interaction-targeted", "interaction-mass"] }
        ];

        var actual = CutLabRoleOverrideRules.ApplyToContext(context, overrides, pool, commanders);

        Assert.Equal(new[] { "draw", "ramp" }, actual.RolesByCardName[Spell].OrderBy(role => role, StringComparer.Ordinal));
        Assert.Same(context, CutLabRoleOverrideRules.ApplyToContext(context, [commanderOverride], pool, commanders));
        Assert.Same(context, CutLabRoleOverrideRules.ApplyToContext(context, null, pool, commanders));
    }

    /// <summary>Shows that the full type line is what keeps a land back face from gaining ramp.</summary>
    [Fact]
    public void ApplyToContext_RampRulingWithLandBackFace_OnlyAddsRampWhenTypeLineIsBlank()
    {
        var context = CreateContext();
        var poolCard = new CutLabPoolCard { Name = Spell };
        CutLabRoleOverride[] overrides = [new() { Name = Spell, Added = ["ramp"] }];
        Assert.Equal(new[] { "draw" }, context.RolesByCardName[Spell]);

        var blankType = CutLabRoleOverrideRules.ApplyToContext(context, overrides, [poolCard], []);
        var fullType = CutLabRoleOverrideRules.ApplyToContext(context, overrides,
            [poolCard with { TypeLine = "Legendary Enchantment // Legendary Land" }], []);

        Assert.Contains("ramp", blankType.RolesByCardName[Spell]);
        Assert.DoesNotContain("ramp", fullType.RolesByCardName[Spell]);
        Assert.Same(context, fullType);
    }

    private static CutLabAnalysisContext CreateContext()
    {
        var card = new CutLabAnalyzedCard(Spell, 3, false, ["draw"], []);
        return new CutLabAnalysisContext(
            [card],
            new Dictionary<string, IReadOnlyList<string>> { [Spell] = card.Roles },
            new Dictionary<string, int> { ["draw"] = 1 },
            0,
            ManabaseMode.Focused,
            new CutLabClassificationContext([], true, true,
                new Dictionary<string, IReadOnlyList<string>>(), new Dictionary<string, CutLabCardComboMembership>()),
            []);
    }
}
