using DeckFlow.Core.Normalization;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks how the card-name matcher ranks nearby names and split faces.</summary>
public sealed class ClosestCardNameTests
{
    /// <summary>Verifies that a close match can come from a full card name or its front face.</summary>
    [Fact]
    public void FindsClosestFullNameOrFrontFace()
    {
        Assert.Equal("Rhystic Study", ClosestCardName.Find("  RHYSTIC STUDDY ", ["Mystic Study", "Rhystic Study"]));
        Assert.Equal("Front // Back", ClosestCardName.Find("Fronnt", ["Front // Back", "Other"]));
        Assert.Equal("Front // Back", ClosestCardName.Find("Front // Bacck", ["Front // Black", "Front // Back"]));
    }

    /// <summary>Verifies that equal edit distances retain the input candidate order.</summary>
    [Fact]
    public void BreaksTiesByCandidateOrder()
    {
        Assert.Equal("Bat", ClosestCardName.Find("Cat", ["Bat", "Hat"]));
        Assert.Equal("Hat", ClosestCardName.Find("Cat", ["Hat", "Bat"]));
    }

    /// <summary>Verifies the edit-distance cutoff for suggestions.</summary>
    [Fact]
    public void LimitsDistanceToAtMostOneOrAQuarterOfTheNameLength()
    {
        Assert.Equal("A", ClosestCardName.Find("B", ["A"]));
        Assert.Equal("123456AB", ClosestCardName.Find("12345678", ["123456AB"]));
        Assert.Null(ClosestCardName.Find("1234567", ["12345AB"]));
        Assert.Null(ClosestCardName.Find("Xyzzy", ["Rhystic Study"]));
    }
}
