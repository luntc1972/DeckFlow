using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.CutLab;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Covers group membership, fallback labels, and deterministic ordering.</summary>
public sealed class AgentDeckGroupingTests
{
    /// <summary>Checks type order, quantities, and the missing-type fallback.</summary>
    [Fact]
    public void Build_TypeWithCommanderAndMissingType_UsesCoreOrderAndOmitsEmptyGroups()
    {
        var rows = new[]
        {
            Row("Unknown", "", 2),
            Row("Forest", "Land", 4),
            Row("Leader", "Creature", 1, AgentZone.CommandZone),
            Row("Bear", "Creature", 3)
        };

        var groups = AgentDeckGrouping.Build(rows, AgentDeckGroupMode.Type, AgentCardDetailState.Available);

        Assert.Equal(new[] { "Commander", "Creature", "Land (front face)", "Type not available" },
            groups.Select(group => group.Title));
        Assert.Equal(new[] { 1, 3, 4, 2 }, groups.Select(group => group.Count));
        Assert.Equal("Bear", Assert.Single(groups[1].Rows).Name);
    }

    [Fact]
    public void Build_SpellWithLandBackFace_LabelsEachLandCountAndKeepsOtherTitles()
    {
        var rows = new[]
        {
            Row("Forest", "Land", 4) with { Roles = [CutLabRoleKeys.Lands] },
            Row("Bala Ged Recovery // Bala Ged Sanctuary", "Sorcery") with
            {
                Roles = [CutLabRoleKeys.Lands, CutLabRoleKeys.Recursion]
            }
        };

        var byType = AgentDeckGrouping.Build(rows, AgentDeckGrouping.ParseMode("Type"), AgentCardDetailState.Available);
        var byRole = AgentDeckGrouping.Build(rows, AgentDeckGrouping.ParseMode("Role"), AgentCardDetailState.Available);

        Assert.Equal(new[] { "Sorcery", "Land (front face)" }, byType.Select(group => group.Title));
        Assert.Equal(4, byType[1].Count);
        Assert.Equal(new[] { "Lands (playable as a land)", "Recursion" }, byRole.Select(group => group.Title));
        Assert.Equal(5, byRole[0].Count);
        Assert.Equal("lands", CutLabRoleKeys.Lands);
    }

    /// <summary>Checks Core role order and distinct handling of Other and unavailable roles.</summary>
    [Fact]
    public void Build_RolesWithCommanderMultipleRolesAndUnknownKeys_UsesCoreOrderAndFallback()
    {
        var leader = Row("Leader", "Creature", 1, AgentZone.CommandZone) with
        {
            Roles = [CutLabRoleKeys.Tutor, CutLabRoleKeys.Ramp]
        };
        var rows = new[]
        {
            Row("Unknown") with { Roles = ["unrecognized"] },
            Row("Resolved") with { Roles = [CutLabRoleKeys.Residual] },
            Row("Empty") with { Roles = [] },
            Row("Missing"),
            Row("Returns") with { Roles = [CutLabRoleKeys.Recursion] },
            Row("Wins") with { Roles = [CutLabRoleKeys.Wincons] },
            leader
        };

        var groups = AgentDeckGrouping.Build(rows, AgentDeckGroupMode.Role, AgentCardDetailState.Available);

        Assert.Equal(new[] { "Commander", "Ramp", "Win conditions", "Tutors", "Recursion", "Other", "Role not available" },
            groups.Select(group => group.Title));
        Assert.All(new[] { groups[0], groups[1], groups[3] }, group => Assert.Same(leader, Assert.Single(group.Rows)));
        Assert.Equal(new[] { "Empty", "Missing", "Unknown" }, groups[^1].Rows.Select(row => row.Name));
    }

    /// <summary>Checks category order, case folding, membership and fallback counts.</summary>
    [Fact]
    public void Build_OwnerCategoriesWithCaseVariantsAndMultipleMembership_GroupsByCategoryOnly()
    {
        var alpha = Row("Alpha") with
        {
            Categories = ["zoo", "Elves", "ELVES"],
            Quantity = 2,
            Roles = [CutLabRoleKeys.Ramp]
        };
        var beta = Row("Beta") with { Categories = ["elves"] };
        var uncategorized = Row("Gamma") with { Categories = [" "] };
        var commander = Row("Leader") with { Zone = AgentZone.CommandZone };
        var groups = AgentDeckGrouping.Build([beta, commander, alpha, uncategorized],
            AgentDeckGroupMode.Categories, AgentCardDetailState.Available);

        Assert.Equal(new[] { "Commander", "Elves", "zoo", "Uncategorized" }, groups.Select(group => group.Title));
        Assert.Equal(new[] { 1, 3, 2, 1 }, groups.Select(group => group.Count));
        Assert.Equal(new[] { alpha, beta }, groups[1].Rows);
        Assert.Equal(alpha, Assert.Single(groups[2].Rows));
        Assert.Equal(uncategorized, Assert.Single(groups[3].Rows));
    }

    [Fact]
    public void Build_CategoriesWithMixedCase_SortsIgnoringCase()
    {
        var row = Row("Alpha") with { Categories = ["Zoo", "elves"] };

        var groups = AgentDeckGrouping.Build([row], AgentDeckGroupMode.Categories, AgentCardDetailState.Available);

        Assert.Equal(new[] { "elves", "Zoo" }, groups.Select(group => group.Title));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("sv-SE")]
    public void Build_CategoriesUnderDifferentCultures_SortsOrdinally(string cultureName)
    {
        var previousCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(cultureName);
            var row = Row("Alpha") with { Categories = ["äther", "zoo"] };

            var groups = AgentDeckGrouping.Build([row], AgentDeckGroupMode.Categories, AgentCardDetailState.Available);

            Assert.Equal(new[] { "zoo", "äther" }, groups.Select(group => group.Title));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previousCulture;
        }
    }

    /// <summary>Checks that the tie-breakers produce the same order regardless of input order.</summary>
    [Fact]
    public void Build_EqualNames_SortsByZoneAndCardIdAcrossCalls()
    {
        var lowId = new Guid("00000000-0000-0000-0000-000000000001");
        var highId = new Guid("00000000-0000-0000-0000-000000000002");
        var mainLow = Row("Echo") with { CardId = lowId, Roles = [CutLabRoleKeys.Ramp] };
        var mainHigh = mainLow with { CardId = highId };
        var commander = mainLow with { Zone = AgentZone.CommandZone };

        foreach (var rows in new[] { new[] { commander, mainHigh, mainLow }, new[] { mainLow, commander, mainHigh } })
        {
            var groups = AgentDeckGrouping.Build(rows, AgentDeckGroupMode.Role, AgentCardDetailState.Available);
            Assert.Equal(new[] { mainLow, mainHigh, commander }, groups[1].Rows);
        }
    }

    private static AgentDeckCardRow Row(string name, string type = "Creature", int quantity = 1,
        AgentZone zone = AgentZone.MainDeck) => new(name, quantity, zone, type, "", false, false, false);
}
