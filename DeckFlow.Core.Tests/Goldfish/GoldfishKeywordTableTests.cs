using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishKeywordTable;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies the keyword inventory and the lookup of its entries.</summary>
public sealed class GoldfishKeywordTableTests
{
    /// <summary>Checks the keyword inventory for duplicate names and rule numbers.</summary>
    [Fact]
    public void InventoryHasUniqueNamesAndRuleNumbers()
    {
        Assert.Equal(195, Rows.Count(row => row.Section == Section.Ability));
        Assert.Equal(71, Rows.Count(row => row.Section == Section.Action));
        Assert.Equal(Rows.Count, Rows.Select(row => row.RuleNumber).Distinct().Count());
        foreach (var section in Rows.GroupBy(row => row.Section))
        {
            Assert.Equal(section.Count(), section.Select(row => row.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        Assert.All(Rows.Where(row => row.Status == Status.Played),
            row => Assert.False(string.IsNullOrWhiteSpace(row.Note)));
    }

    /// <summary>Finds supported keywords with parameters and handles unknown names.</summary>
    [Theory]
    [InlineData("wArD {2}", Status.Played)]
    [InlineData("Ward—Pay 3 life", Status.Played)]
    [InlineData("Crew 3", Status.NotPlayed)]
    [InlineData("Protection from red", Status.Played)]
    [InlineData("Cycling {2}", Status.Played)]
    [InlineData("Transmute {1}{U}{B}", Status.Played)]
    [InlineData("Reach", Status.NoEffectHere)]
    [InlineData("An unlisted keyword", Status.NotPlayed)]
    public void LookupAcceptsParametersAndUnknownKeywords(string keyword, Status expected)
    {
        Assert.Equal(expected, Lookup(keyword));
    }
}
