using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests.OracleTags;

public sealed class OracleTagShadowComparerTests
{
    private static OracleTagShadowCard Card(string name = "Counter", int? rank = null) =>
        new(Guid.NewGuid(), name, rank, true,
            new CardFact { Name = name, Quantity = 1, TypeLine = "Instant", OracleText = "Counter target spell." });

    private static OracleTagShadowComparison Compare(OracleTagShadowCard[] cards,
        Func<Guid, IReadOnlyList<string>> roles, string[]? mapped = null, int examples = 25) =>
        OracleTagShadowComparer.Compare(cards, roles, mapped ?? [CutLabRoleKeys.InteractionTargeted], examples);

    private static void VerifyHand(OracleTagShadowCard card) =>
        Assert.Contains(CutLabRoleKeys.InteractionTargeted,
            CutLabRoleAssigner.AssignRoles(card.Fact, [], ManabaseMode.Cedh));

    [Fact]
    public void Compare_BothAgree_CountsBoth()
    {
        var card = Card();
        VerifyHand(card);
        var role = Assert.Single(Compare([card], _ => [CutLabRoleKeys.InteractionTargeted]).Roles);
        Assert.Equal(1, role.Both);
        Assert.Equal(0, role.HandOnly);
        Assert.Equal(0, role.TagOnly);
        Assert.Equal(1d, role.Agreement);
    }

    [Fact]
    public void Compare_HandOnly_And_TagOnly_Buckets()
    {
        var counter = Card();
        VerifyHand(counter);
        var draw = Card("Draw") with { Fact = new CardFact { Name = "Draw", Quantity = 1, TypeLine = "Sorcery", OracleText = "Draw two cards." } };
        var hand = CutLabRoleAssigner.AssignRoles(draw.Fact, [], ManabaseMode.Cedh);
        Assert.Contains(CutLabRoleKeys.Draw, hand);
        Assert.DoesNotContain(CutLabRoleKeys.InteractionTargeted, hand);
        var role = Assert.Single(Compare([counter, draw], id => id == draw.OracleId ? [CutLabRoleKeys.InteractionTargeted] : []).Roles);
        Assert.Equal(1, role.HandOnly);
        Assert.Equal(1, role.TagOnly);
        Assert.Equal(0d, role.Agreement);
        Assert.Equal(counter, Assert.Single(role.HandOnlyExamples));
        Assert.Equal(draw, Assert.Single(role.TagOnlyExamples));
    }

    [Fact]
    public void Compare_UnmappedRole_ListedNotScored()
    {
        var result = Compare([], _ => []);
        Assert.Contains(CutLabRoleKeys.Draw, result.UnmappedRoles);
        Assert.DoesNotContain(CutLabRoleKeys.Residual, result.UnmappedRoles);
        Assert.DoesNotContain(result.Roles, role => role.Role == CutLabRoleKeys.Draw);
    }

    [Fact]
    public void Compare_CardNotInIndex_CountedNoMappedTagRoles()
    {
        var card = Card();
        VerifyHand(card);
        Assert.Equal(1, Compare([card], _ => []).NoMappedTagRoles);
    }

    [Fact]
    public void Report_Examples_OrderedByEdhrecRank_NullsLast()
    {
        var cards = new[] { Card("Z"), Card("B", 1), Card("A", 1), Card("C", 2) };
        foreach (var card in cards) VerifyHand(card);
        var all = Assert.Single(Compare(cards, _ => []).Roles);
        Assert.Equal(new[] { "A", "B", "C", "Z" }, all.HandOnlyExamples.Select(card => card.Name));
        var limited = Assert.Single(Compare(cards, _ => [], examples: 2).Roles);
        Assert.Equal(4, limited.HandOnly);
        Assert.Equal(new[] { "A", "B" }, limited.HandOnlyExamples.Select(card => card.Name));
        Assert.Equal(new[] { "A", "B", "C", "Z" }, limited.HandOnlyDisagreements.Select(card => card.Name));
    }

    [Fact]
    public void Compare_Agreement_ZeroDenominator_IsZero() =>
        Assert.Equal(0d, Assert.Single(Compare([], _ => []).Roles).Agreement);
}
