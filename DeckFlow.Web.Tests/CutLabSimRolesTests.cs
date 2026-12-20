using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Verifies final role lookup, degradation, and simulation cache inputs.</summary>
public sealed class CutLabSimRolesTests
{
    /// <summary>Card order, name formatting, and role order do not affect the fingerprint.</summary>
    [Fact]
    public void From_SameRolesDifferentOrder_SameFingerprint()
    {
        var first = Context(new Dictionary<string, IReadOnlyList<string>>
        {
            ["First Card"] = ["draw", "engines"],
            ["Second Card"] = ["ramp"],
        });
        var second = Context(new Dictionary<string, IReadOnlyList<string>>
        {
            ["second card"] = ["ramp"],
            ["  FIRST   CARD "] = ["engines", "draw"],
        });

        Assert.Equal(CutLabSimRoles.From(first).Fingerprint, CutLabSimRoles.From(second).Fingerprint);
    }

    /// <summary>Changing a card's roles invalidates the fingerprint.</summary>
    [Fact]
    public void From_RoleAdded_FingerprintChanges()
    {
        Assert.NotEqual(CutLabSimRoles.From(Context(["draw"])).Fingerprint,
            CutLabSimRoles.From(Context(["draw", "engines"])).Fingerprint);
    }

    /// <summary>Missing combo data degrades final roles.</summary>
    [Fact]
    public void From_ComboDataUnavailable_Degraded()
    {
        var context = Context(["draw"]);
        context = context with { Classification = context.Classification with { ComboDataAvailable = false } };

        Assert.True(CutLabSimRoles.From(context).Degraded);
    }

    /// <summary>Missing category data degrades final roles.</summary>
    [Fact]
    public void From_CategoryDataUnavailable_Degraded()
    {
        var context = Context(["draw"]);
        context = context with { Classification = context.Classification with { CategoryDataAvailable = false } };

        Assert.True(CutLabSimRoles.From(context).Degraded);
    }

    /// <summary>An unresolved card degrades final roles even when sources are available.</summary>
    [Fact]
    public void From_UnresolvedCard_Degraded()
    {
        var context = Context(["draw"]) with { UnresolvedCardNames = new HashSet<string> { "missing card" } };

        Assert.True(CutLabSimRoles.From(context).Degraded);
    }

    /// <summary>A resolved card with zero roles still has a complete role lookup.</summary>
    [Fact]
    public void From_ResolvedCardZeroRoles_NotDegraded()
    {
        var roles = CutLabSimRoles.From(Context(Array.Empty<string>()));

        Assert.False(roles.Degraded);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<string>>(roles.RolesFor("Test Card")));
    }

    /// <summary>Each baseline simulation input independently invalidates the stamp.</summary>
    [Theory]
    [InlineData("role")]
    [InlineData("commander")]
    [InlineData("quantity")]
    [InlineData("mode")]
    [InlineData(nameof(CutLabGoalSettings.CommanderByTurn))]
    [InlineData(nameof(CutLabGoalSettings.EngineByTurn))]
    [InlineData(nameof(CutLabGoalSettings.RepresentativeLineByTurn))]
    public void BaselineStampFor_EachInputChanged_StampChanges(string changedInput)
    {
        var poolCard = new CutLabPoolCard { Name = "Test Card", Quantity = 1 };
        var goals = new CutLabGoalSettings();
        var roles = CutLabSimRoles.From(Context(["draw"]));
        string baseline = roles.BaselineStampFor([poolCard], ["Commander"], ManabaseMode.Casual, goals);

        var changedGoals = changedInput switch
        {
            nameof(CutLabGoalSettings.CommanderByTurn) => goals with { CommanderByTurn = goals.CommanderByTurn + 1 },
            nameof(CutLabGoalSettings.EngineByTurn) => goals with { EngineByTurn = goals.EngineByTurn + 1 },
            nameof(CutLabGoalSettings.RepresentativeLineByTurn) =>
                goals with { RepresentativeLineByTurn = goals.RepresentativeLineByTurn + 1 },
            _ => goals,
        };
        var changedRoles = changedInput == "role" ? CutLabSimRoles.From(Context(["draw", "engines"])) : roles;
        string changed = changedRoles.BaselineStampFor(
            [changedInput == "quantity" ? poolCard with { Quantity = 2 } : poolCard],
            [changedInput == "commander" ? "Other Commander" : "Commander"],
            changedInput == "mode" ? ManabaseMode.Focused : ManabaseMode.Casual,
            changedGoals);

        Assert.Matches("^final-roles:v1:[0-9a-f]{64}$", baseline);
        Assert.NotEqual(baseline, changed);
    }

    /// <summary>Lookup treats spelling differences in case and whitespace as equivalent.</summary>
    [Fact]
    public void RolesFor_CaseAndSpacingDiffer_Found()
    {
        Assert.Equal(["draw"], CutLabSimRoles.From(Context(["draw"])).RolesFor("  TEST   CARD "));
    }

    /// <summary>Unknown names have no role list.</summary>
    [Fact]
    public void RolesFor_Unknown_ReturnsNull()
    {
        Assert.Null(CutLabSimRoles.From(Context(["draw"])).RolesFor("Unknown Card"));
    }

    private static CutLabAnalysisContext Context(IReadOnlyList<string> roles) =>
        Context(new Dictionary<string, IReadOnlyList<string>> { ["Test Card"] = roles });

    private static CutLabAnalysisContext Context(IReadOnlyDictionary<string, IReadOnlyList<string>> roles) =>
        new([], roles, new Dictionary<string, int>(), 0, ManabaseMode.Casual,
            new CutLabClassificationContext([], true, true, new Dictionary<string, IReadOnlyList<string>>(),
                new Dictionary<string, CutLabCardComboMembership>()), []);
}
