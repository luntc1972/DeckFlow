using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Tests;

/// <summary>Coverage for the Cut Lab pool-length and non-commander card-count validation guards.</summary>
public sealed class CutLabPoolValidatorTests
{
    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(150)]
    [InlineData(151)]
    public void CountPool_CommanderAppearsOnMultipleBoards_ExcludesEveryCopy(int poolSize)
    {
        var counts = CutLabPoolValidator.CountPool(
            [
                ("Commander", "commander", 1),
                ("COMMANDER", "mainboard", 1),
                ("commander", "sideboard", 1),
                ("Other flagged card", "commander", 1),
                ("Main card", "mainboard", poolSize - 3),
                ("Side card", "sideboard", 1),
                ("Considering card", "maybeboard", 1)
            ],
            ["Commander"]);

        Assert.Equal(poolSize - 2, counts.MainboardCount);
        Assert.Equal(1, counts.SideboardCount);
        Assert.Equal(1, counts.MaybeboardCount);
    }

    [Fact]
    public void ValidateCardCount_UnderMinimumWithExcludedSideboard_AppendsSideboardHint()
    {
        var selection = new CutLabBoardSelection(false, false, false, 37, 0);

        var exception = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(98, boardSelection: selection));

        Assert.Equal("This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead. This deck also has 37 sideboard cards that were left out — tick Include sideboard to add them.", exception.Message);
    }

    [Fact]
    public void ValidateCardCount_UnderMinimumWithExcludedConsidering_AppendsConsideringHint()
    {
        var selection = new CutLabBoardSelection(false, false, false, 0, 5);

        var exception = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(98, boardSelection: selection));

        Assert.Equal("This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead. This deck also has 5 considering / maybeboard cards that were left out — tick Include considering / maybeboard to add them.", exception.Message);
    }

    [Fact]
    public void ValidateCardCount_UnderMinimumWithBothBoardsExcluded_SideboardHintPrecedesConsideringHint()
    {
        var selection = new CutLabBoardSelection(false, false, false, 37, 5);

        var exception = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(98, boardSelection: selection));

        Assert.Equal("This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead. This deck also has 37 sideboard cards that were left out — tick Include sideboard to add them. This deck also has 5 considering / maybeboard cards that were left out — tick Include considering / maybeboard to add them.", exception.Message);
    }

    [Fact]
    public void ValidateCardCount_UnderMinimumWithSideboardIncluded_NoSideboardHint()
    {
        var selection = new CutLabBoardSelection(true, false, false, 3, 0);

        var exception = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(98, boardSelection: selection));

        Assert.Equal("This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead.", exception.Message);
    }

    [Fact]
    public void ValidateCardCount_UnderMinimumBoardsUnavailable_AppendsMoxfieldBlockedHint()
    {
        var selection = new CutLabBoardSelection(false, false, true, 0, 0);

        var exception = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(98, boardSelection: selection));

        Assert.Equal("This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead. Moxfield blocked our server, so sideboard and considering cards could not be loaded — paste the Moxfield export text or use the DeckFlow Bridge extension.", exception.Message);
    }

    [Theory]
    [InlineData(100)] // 101 total with commander -> reject
    [InlineData(50)]
    public void ValidateCardCount_CountAtOrBelowMaximumDeckSize_ThrowsAlreadyAtOrBelow100Message(int nonCommanderCardCount)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(nonCommanderCardCount));

        Assert.Equal(
            "This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead.",
            exception.Message);
    }

    [Theory]
    [InlineData(101)] // 102 total with commander -> valid lower bound
    [InlineData(150)] // 151 total = 150 pool + commander -> VALID
    public void ValidateCardCount_CountWithin101To150Inclusive_DoesNotThrow(int nonCommanderCardCount)
    {
        var exception = Record.Exception(() => CutLabPoolValidator.ValidateCardCount(nonCommanderCardCount));

        Assert.Null(exception);
    }

    [Theory]
    [InlineData(151)] // 152 total with commander -> reject
    [InlineData(300)]
    public void ValidateCardCount_CountAboveSupportedRange_ThrowsExceedsCapMessage(int nonCommanderCardCount)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CutLabPoolValidator.ValidateCardCount(nonCommanderCardCount, new BoardCounts
            {
                MainboardCount = nonCommanderCardCount,
            }));

        Assert.Equal(
            $"This pool has {nonCommanderCardCount} non-commander cards — over Cut Lab's 150 max. Main {nonCommanderCardCount} · Sideboard 0 · Considering/Maybe 0.",
            exception.Message);
    }

    [Fact]
    public void ValidateCardCount_OutOfRangeBranches_UseDistinctMessages()
    {
        var tooSmall = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(100));
        var tooLarge = Assert.Throws<InvalidOperationException>(
            () => CutLabPoolValidator.ValidateCardCount(151, new BoardCounts
            {
                MainboardCount = 120,
                SideboardCount = 20,
                MaybeboardCount = 11,
            }));

        Assert.NotEqual(tooSmall.Message, tooLarge.Message);
    }

    [Fact]
    public void ValidateCardCount_CountAboveSupportedRange_ReportsBoardBreakdown()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CutLabPoolValidator.ValidateCardCount(154, new BoardCounts
            {
                MainboardCount = 120,
                SideboardCount = 22,
                MaybeboardCount = 12,
            }));

        Assert.Contains("Main 120", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Sideboard 22", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Considering/Maybe 12", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 160, 1, 0, "")]
    [InlineData(false, 160, 1, 0, "")]
    [InlineData(true, 150, 2, 3, "Deselect both the sideboard and considering list to fit.")]
    [InlineData(false, 150, 2, 3, "Deselect both the sideboard and considering list to fit.")]
    [InlineData(true, 149, 2, 1, "Deselect the sideboard to fit.")]
    [InlineData(false, 149, 2, 1, "Deselect the sideboard to fit.")]
    [InlineData(true, 149, 1, 2, "Deselect the considering list to fit.")]
    [InlineData(false, 149, 1, 2, "Deselect the considering list to fit.")]
    [InlineData(true, 149, 1, 1, "Deselect the sideboard or considering list to fit.")]
    [InlineData(false, 149, 1, 1, "Deselect the sideboard or considering list to fit.")]
    public void ValidateCardCount_OverMaximum_OnlySuggestsRemovalsThatFit(
        bool commanderResolved,
        int mainboardCount,
        int sideboardCount,
        int consideringCount,
        string expectedAdvice)
    {
        var boardCounts = new BoardCounts
        {
            MainboardCount = mainboardCount,
            SideboardCount = sideboardCount,
            MaybeboardCount = consideringCount,
        };
        var exception = Assert.Throws<InvalidOperationException>(() => CutLabPoolValidator.ValidateCardCount(
            mainboardCount + sideboardCount + consideringCount,
            boardCounts,
            commanderResolved: commanderResolved));

        const string AdvicePrefix = "Deselect ";
        int adviceStart = exception.Message.IndexOf(AdvicePrefix, StringComparison.Ordinal);
        string advice = adviceStart < 0 ? string.Empty : exception.Message[adviceStart..];

        Assert.Equal(expectedAdvice, advice);
    }

    [Fact]
    public void ValidateSourceLength_LengthAboveMaximum_ThrowsOversizedInputMessage()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CutLabPoolValidator.ValidateSourceLength(CutLabPoolValidator.MaxDeckSourceChars + 1));

        Assert.Contains("That deck input is too large to import.", exception.Message, StringComparison.Ordinal);
    }
}
