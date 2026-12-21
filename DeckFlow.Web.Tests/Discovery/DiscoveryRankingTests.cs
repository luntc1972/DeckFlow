using DeckFlow.Core.Knowledge.Discovery;
using Xunit;

namespace DeckFlow.Web.Tests.Discovery;

public sealed class DiscoveryRankingTests
{
    private static DiscoveryCandidate Candidate => new(
        "a", "oracle", "z", 5, "Creature", null, [], "legal", [], [], 1, 1, []);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Rank_EachKeyTakesPrecedenceOverLaterKeys(int key)
    {
        var preferred = key switch
        {
            0 => Candidate with { CommanderObservationCount = 2 },
            1 => Candidate with { MaxCategoryDeckCount = 2 },
            2 => Candidate with { Evidence = ["evidence"] },
            3 => Candidate with { ManaValue = 4 },
            4 => Candidate with { Name = "A" },
            _ => Candidate with { ScryfallId = "A" }
        };
        var other = key switch
        {
            0 => Candidate with { MaxCategoryDeckCount = 100 },
            1 => Candidate with { Evidence = ["one", "two"] },
            2 => Candidate with { ManaValue = 0 },
            3 => Candidate with { Name = "A" },
            4 => Candidate with { ScryfallId = "A" },
            _ => Candidate with { ScryfallId = "a" }
        };

        Assert.Equal(new[] { preferred, other }, DiscoveryRanking.Rank([other, preferred]));
        Assert.Equal(new[] { preferred, other }, DiscoveryRanking.Rank([preferred, other]));
    }

    [Fact]
    public void Rank_NullPrintingIdComesFirstOnOtherwiseEqualCandidates()
    {
        var withoutId = Candidate with { ScryfallId = null };
        Assert.Equal(new[] { withoutId, Candidate }, DiscoveryRanking.Rank([Candidate, withoutId]));
    }

    [Fact]
    public void Rank_EmptyInputIsEmpty()
        => Assert.Empty(DiscoveryRanking.Rank([]));
}
