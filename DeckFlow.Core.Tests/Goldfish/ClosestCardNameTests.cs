using DeckFlow.Core.Normalization;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class ClosestCardNameTests
{
    [Fact]
    public void FindsClosestFullNameOrFrontFace()
    {
        Assert.Equal("Rhystic Study", ClosestCardName.Find("  RHYSTIC STUDDY ", ["Mystic Study", "Rhystic Study"]));
        Assert.Equal("Front // Back", ClosestCardName.Find("Fronnt", ["Front // Back", "Other"]));
        Assert.Equal("Front // Back", ClosestCardName.Find("Front // Bacck", ["Front // Black", "Front // Back"]));
    }

    [Fact]
    public void BreaksTiesByCandidateOrder()
    {
        Assert.Equal("Bat", ClosestCardName.Find("Cat", ["Bat", "Hat"]));
        Assert.Equal("Hat", ClosestCardName.Find("Cat", ["Hat", "Bat"]));
    }

    [Fact]
    public void LimitsDistanceToAtMostOneOrAQuarterOfTheNameLength()
    {
        Assert.Equal("A", ClosestCardName.Find("B", ["A"]));
        Assert.Equal("123456AB", ClosestCardName.Find("12345678", ["123456AB"]));
        Assert.Null(ClosestCardName.Find("1234567", ["12345AB"]));
        Assert.Null(ClosestCardName.Find("Xyzzy", ["Rhystic Study"]));
    }
}
