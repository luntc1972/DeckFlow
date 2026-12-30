using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks that sparse deck facts use the selected rules during construction and rebuilds.</summary>
public sealed class GoldfishDeckRuleSnapshotTests
{
    /// <summary>A disabled bundled rule stays disabled when a swap comparison rebuilds the deck.</summary>
    [Fact]
    public void Construct_SparseUrzaDisabled_ExcludesRuleFromDeckAndSwapFacts()
    {
        var folder = Directory.CreateTempSubdirectory();
        GoldfishCardRules rules;
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "urza.json"),
                """{"card":"Urza, Lord High Artificer","enabled":false}""");
            rules = GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        var captain = new GoldfishCard { Name = "Captain" };
        var urza = new GoldfishCard { Name = "Urza, Lord High Artificer", IsPermanent = true, IsCreature = true };
        GoldfishCard[] library = [urza, .. Enumerable.Repeat(new GoldfishCard { Name = "Filler" }, 59)];
        var standard = new GoldfishDeck([captain], library, []);
        var selected = new GoldfishDeck([captain], library, [], rules);

        Assert.Single(standard.Facts.Cards[1].Rules);
        Assert.NotEqual(standard.CardRules.Hash, selected.CardRules.Hash);
        Assert.Empty(selected.Facts.Cards[1].Rules);
        var initialized = new GoldfishDeck([captain], library, []) { CardRules = rules };
        var copied = standard with { CardRules = rules };
        Assert.Empty(initialized.Facts.Cards[1].Rules);
        Assert.Empty(copied.Facts.Cards[1].Rules);
        Assert.Single(standard.Facts.Cards[1].Rules);
        var comparison = SwapTester.ContributionBaseline(selected, ["Filler"]);
        Assert.NotNull(comparison);
        Assert.Same(rules, comparison.CardRules);
        Assert.Empty(comparison.Facts.Cards[1].Rules);
    }
}
