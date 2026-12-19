using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Tests the agent-owned Game Changer list and its digest.</summary>
public sealed class AgentGameChangerListTests
{
    private static readonly DateOnly EffectiveDate = new(2026, 12, 11);

    /// <summary>The canonical digest ignores input order and repeated names.</summary>
    [Fact]
    public void TryCreate_ReorderedAndRepeatedNames_ProducesCanonicalDigest()
    {
        var list = AgentGameChangerList.TryCreate(EffectiveDate, ["Alpha", "Beta"])!;
        var reordered = AgentGameChangerList.TryCreate(EffectiveDate, ["Beta", "Alpha", "Beta"])!;

        Assert.Equal("c4457665fd3e62b0c9fc21865ea17bb837f9b86b2c2fa353f693eda8c9e97760", list.Sha256);
        Assert.Equal(list.Sha256, reordered.Sha256);
    }

    /// <summary>Adding a name changes the digest.</summary>
    [Fact]
    public void TryCreate_AddedName_ChangesDigest()
    {
        var list = AgentGameChangerList.TryCreate(EffectiveDate, ["Alpha"])!;
        var expanded = AgentGameChangerList.TryCreate(EffectiveDate, ["Alpha", "Beta"])!;

        Assert.NotEqual(list.Sha256, expanded.Sha256);
    }

    /// <summary>The digest consists of 64 lowercase hexadecimal characters.</summary>
    [Fact]
    public void TryCreate_ValidNames_ProducesLowercaseHexDigest()
    {
        var list = AgentGameChangerList.TryCreate(EffectiveDate, ["Alpha"])!;

        Assert.Matches("\\A[0-9a-f]{64}\\z", list.Sha256);
    }

    /// <summary>Membership matches a full card name regardless of case.</summary>
    [Fact]
    public void Contains_DifferentCasing_MatchesFullName()
    {
        var list = AgentGameChangerList.TryCreate(EffectiveDate, ["Fixture First"])!;

        Assert.True(list.Contains("fIXTURE fIRST"));
        Assert.False(list.Contains("Fixture"));
    }
}
