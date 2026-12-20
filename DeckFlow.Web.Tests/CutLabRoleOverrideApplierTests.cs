using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabRoleOverrideApplierTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_ConditionalEnablersAddition_PreservesOtherOverrideKeys(bool active)
    {
        CutLabAnalysisContext context = CreateContext([new CutLabAnalyzedCard("Card", 1, false, ["ramp"], [])])
            with
        {
            ActiveTriggerFamilies = active ? ["lifegain"] : []
        };
        CutLabRoleOverride item = new() { Name = "Card", Added = ["enablers", "stax"] };

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context, [item]);

        Assert.Equal(active, result.RolesByCardName["Card"].Contains("enablers"));
        Assert.Contains("stax", result.RolesByCardName["Card"]);
        Assert.Contains("enablers", item.Added);
        Assert.Equal(active ? 1 : 0, result.RoleCounts.GetValueOrDefault("enablers"));
    }

    [Fact]
    public void Apply_ActiveFamilyRemoval_RemovesAssignedEnablers()
    {
        CutLabAnalysisContext context = CreateContext([new CutLabAnalyzedCard("Card", 1, false, ["ramp", "enablers"], [])])
            with
        {
            ActiveTriggerFamilies = ["lifegain"]
        };

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context, [new CutLabRoleOverride { Name = "Card", Removed = ["enablers"] }]);

        Assert.DoesNotContain("enablers", result.RolesByCardName["Card"]);
        Assert.False(result.RoleCounts.ContainsKey("enablers"));
    }

    [Fact]
    public void RoleOverrideApplier_EmptyOverrides_UsesExistingContext()
    {
        CutLabAnalysisContext context = CreateContext([new CutLabAnalyzedCard("Card", 1, false, ["ramp"], [])]);

        Assert.Same(context, CutLabRoleOverrideApplier.Apply(context, []));
    }

    [Fact]
    public void RoleOverrideApplier_CommanderAndUnresolvedCards_AreUntouched()
    {
        CutLabAnalysisContext context = CreateContext([new CutLabAnalyzedCard("Commander", 1, false, ["ramp"], []) { IsCommander = true }, new CutLabAnalyzedCard("Unknown", 1, false, [], [])]);

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context, [new CutLabRoleOverride { Name = "Commander", Added = ["draw"] }, new CutLabRoleOverride { Name = "Unknown", Added = ["draw"] }]);

        Assert.Equal(["ramp"], result.AnalyzedCards[0].Roles);
        Assert.Empty(result.AnalyzedCards[1].Roles);
    }

    [Fact]
    public void RoleOverrideApplier_UnmatchedOverride_PreservesRoleCounts()
    {
        CutLabAnalysisContext context = CreateContext([new CutLabAnalyzedCard("Card", 1, false, ["ramp"], [])]);

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context, [new CutLabRoleOverride { Name = "Missing", Added = ["draw"] }]);

        Assert.Equal(context.RoleCounts, result.RoleCounts);
    }

    [Fact]
    public void RoleOverrideApplier_QuantityTwo_RecountsAndUsesCaseInsensitiveName()
    {
        CutLabAnalysisContext context = CreateContext([new CutLabAnalyzedCard("Card", 1, false, ["ramp"], []) { Quantity = 2 }]);

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context, [new CutLabRoleOverride { Name = "card", Added = ["draw"], Removed = ["ramp"] }]);

        Assert.Equal(["draw"], result.RolesByCardName["CARD"]);
        Assert.Equal(2, result.RoleCounts["draw"]);
        Assert.False(result.RoleCounts.ContainsKey("ramp"));
    }

    [Fact]
    public void Apply_MultipleCards_NormalizesOverridesOnceWithLastWins()
    {
        CutLabAnalysisContext context = CreateContext([
            new CutLabAnalyzedCard("Card", 2, false, ["ramp"], []) { Quantity = 2 },
            new CutLabAnalyzedCard("Other", 1, false, ["draw"], []),
            new CutLabAnalyzedCard("Third", 1, false, ["stax"], [])]);
        var overrides = new CountingOverrides([
            new() { Name = " card ", Added = ["draw"] },
            new() { Name = "CARD", Added = ["stax"], Removed = ["ramp"] },
            new() { Name = "other", Added = ["ramp"] }]);

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context, overrides);

        Assert.Equal(2, overrides.Enumerations);
        Assert.Equal(new[] { "Card", "Other", "Third" }, result.AnalyzedCards.Select(card => card.Name));
        Assert.Equal(new[] { "stax" }, result.AnalyzedCards[0].Roles);
        Assert.Equal(3, result.RoleCounts["stax"]);
        Assert.Equal(1, result.RoleCounts["ramp"]);
    }

    [Fact]
    public void RoleOverrideApplier_RemovingTagRole_ClearsProvenance()
    {
        CutLabAnalysisContext context = CreateTaggedContext();
        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context,
            [new CutLabRoleOverride { Name = "Card", Removed = ["protection"] }]);

        Assert.DoesNotContain("protection", result.RolesByCardName["Card"]);
        Assert.Empty(result.AnalyzedCards.Single().TagSourcedRoles);
        Assert.Empty(result.TagSourcedRolesByCardName);
    }

    [Fact]
    public void RoleOverrideApplier_NoOverrides_KeepsProvenance()
    {
        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(CreateTaggedContext(), []);

        Assert.Equal(["protection"], result.AnalyzedCards.Single().TagSourcedRoles);
        Assert.Equal(["protection"], result.TagSourcedRolesByCardName["Card"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoleOverrideApplier_QuantityTwo_ProvenanceCaseInsensitive(bool splitRows)
    {
        CutLabAnalysisContext context = CreateTaggedContext();
        if (splitRows)
        {
            CutLabAnalyzedCard card = Assert.Single(context.AnalyzedCards);
            context = context with { AnalyzedCards = [card with { Quantity = 1 }, card with { Name = "cArD", Quantity = 1 }] };
        }

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context,
            [new CutLabRoleOverride { Name = "card", Added = ["draw"] }]);

        Assert.Equal(["draw", "protection"], result.RolesByCardName["CARD"]);
        Assert.Single(result.TagSourcedRolesByCardName);
        Assert.Equal(["protection"], result.TagSourcedRolesByCardName["CARD"]);
        Assert.All(result.AnalyzedCards, card => Assert.Equal(["protection"], card.TagSourcedRoles));
        Assert.Equal(2, result.RoleCounts["protection"]);
    }

    [Fact]
    public void RoleOverrideApplier_ReAddingTagRole_KeepsRoleWithoutProvenance()
    {
        CutLabAnalysisContext context = CreateTaggedContext();
        var removed = new CutLabRoleOverride { Name = "Card", Removed = ["protection"] };
        var reAdded = new CutLabRoleOverride { Name = "Card", Added = ["protection"] };

        Assert.DoesNotContain("protection", CutLabRoleOverrideApplier.Apply(context, [removed]).RolesByCardName["Card"]);

        CutLabAnalysisContext result = CutLabRoleOverrideApplier.Apply(context, [reAdded]);

        Assert.Contains("protection", result.RolesByCardName["Card"]);
        Assert.Empty(result.AnalyzedCards.Single().TagSourcedRoles);
        Assert.Empty(result.TagSourcedRolesByCardName);
    }

    private static CutLabAnalysisContext CreateTaggedContext() =>
        CreateContext([new CutLabAnalyzedCard("Card", 1, false, ["protection"], [])
        {
            Quantity = 2,
            TagSourcedRoles = ["protection"],
        }]) with
        {
            TagSourcedRolesByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Card"] = ["protection"],
            },
        };

    private sealed class CountingOverrides(IReadOnlyList<CutLabRoleOverride> items) : IReadOnlyList<CutLabRoleOverride>
    {
        public int Enumerations { get; private set; }
        public int Count => items.Count;
        public CutLabRoleOverride this[int index] => items[index];
        public IEnumerator<CutLabRoleOverride> GetEnumerator()
        {
            Enumerations++;
            return items.GetEnumerator();
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static CutLabAnalysisContext CreateContext(IReadOnlyList<CutLabAnalyzedCard> cards)
    {
        return new CutLabAnalysisContext(
            cards,
            cards.ToDictionary(card => card.Name, card => card.Roles, StringComparer.OrdinalIgnoreCase),
            cards.SelectMany(card => card.Roles).ToDictionary(role => role, _ => 1, StringComparer.OrdinalIgnoreCase),
            0,
            ManabaseMode.Focused,
            new CutLabClassificationContext([], true, true, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase)),
            []);
    }
}
