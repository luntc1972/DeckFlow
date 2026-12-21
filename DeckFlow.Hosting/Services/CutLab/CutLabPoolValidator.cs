using DeckFlow.Core.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Validation guards for Cut Lab deck-source length and oversized-pool card-count intake rules.</summary>
public static class CutLabPoolValidator
{
    internal static BoardCounts CountPool(
        IEnumerable<(string Name, string Board, int Quantity)> entries,
        IEnumerable<string> commanderNames)
    {
        var counts = CutLabPoolRules.Count(entries, commanderNames);
        return new BoardCounts
        {
            MainboardCount = counts.MainboardCount,
            SideboardCount = counts.SideboardCount,
            MaybeboardCount = counts.MaybeboardCount,
        };
    }

    /// <summary>Maximum allowed deck-input length before import is rejected.</summary>
    public const int MaxDeckSourceChars = 100_000;

    /// <summary>Minimum valid non-commander pool size accepted by Cut Lab.</summary>
    public const int MinPoolCards = CutLabPoolRules.MinPoolCards;

    /// <summary>Maximum valid non-commander pool size accepted by Cut Lab.</summary>
    public const int MaxPoolCards = CutLabPoolRules.MaxPoolCards;

    /// <summary>Rejects oversized raw deck input before any deck loading or resolution work begins.</summary>
    /// <param name="deckSourceLength">Character count of the raw deck input.</param>
    public static void ValidateSourceLength(int deckSourceLength)
    {
        if (deckSourceLength > MaxDeckSourceChars)
        {
            throw new InvalidOperationException("That deck input is too large to import.");
        }
    }

    /// <summary>Rejects non-commander pool sizes outside Cut Lab's supported 101-150 inclusive range.</summary>
    /// <param name="nonCommanderCardCount">Loaded non-commander pool card count, excluding the commander — the commander is the plus one.</param>
    /// <param name="boardCounts">Loaded per-board counts used for the breakdown display.</param>
    /// <param name="validateMaximum">Whether to reject counts above the maximum before resolution is final.</param>
    /// <param name="commanderResolved">Whether at least one commander has been identified.</param>
    /// <param name="boardSelection">Loaded board quantities and inclusion choices used for undersized-pool advice.</param>
    public static void ValidateCardCount(
        int nonCommanderCardCount,
        BoardCounts? boardCounts = null,
        bool validateMaximum = true,
        bool commanderResolved = true,
        CutLabBoardSelection? boardSelection = null)
    {
        if (CutLabPoolRules.IsAccepted(nonCommanderCardCount, validateMaximum))
        {
            return;
        }

        throw new InvalidOperationException(DescribeRejection(nonCommanderCardCount, boardCounts, commanderResolved, boardSelection));
    }

    /// <summary>Builds the user-facing message for a pool size <see cref="CutLabPoolRules.IsAccepted"/> rejected.</summary>
    /// <param name="nonCommanderCardCount">Rejected non-commander pool card count.</param>
    /// <param name="boardCounts">Loaded per-board counts used for the breakdown display.</param>
    /// <param name="commanderResolved">Whether at least one commander has been identified.</param>
    /// <param name="boardSelection">Loaded board quantities and inclusion choices used for undersized-pool advice.</param>
    internal static string DescribeRejection(
        int nonCommanderCardCount,
        BoardCounts? boardCounts,
        bool commanderResolved,
        CutLabBoardSelection? boardSelection)
    {
        if (nonCommanderCardCount < MinPoolCards)
        {
            string message = "This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead.";
            if (boardSelection is { BoardsUnavailable: true })
            {
                message += " Moxfield blocked our server, so sideboard and considering cards could not be loaded — paste the Moxfield export text or use the DeckFlow Bridge extension.";
            }
            else if (boardSelection is not null)
            {
                if (!boardSelection.SideboardIncluded && boardSelection.SideboardCount > 0)
                {
                    message += $" This deck also has {boardSelection.SideboardCount} sideboard cards that were left out — tick Include sideboard to add them.";
                }

                if (!boardSelection.MaybeboardIncluded && boardSelection.MaybeboardCount > 0)
                {
                    message += $" This deck also has {boardSelection.MaybeboardCount} considering / maybeboard cards that were left out — tick Include considering / maybeboard to add them.";
                }
            }

            return message;
        }

        BoardCounts counts = boardCounts ?? new BoardCounts { MainboardCount = nonCommanderCardCount };
        int excessCards = nonCommanderCardCount - MaxPoolCards;
        string advice = (counts.SideboardCount >= excessCards, counts.MaybeboardCount >= excessCards) switch
        {
            (true, true) => " Deselect the sideboard or considering list to fit.",
            (true, false) => " Deselect the sideboard to fit.",
            (false, true) => " Deselect the considering list to fit.",
            _ when counts.SideboardCount + counts.MaybeboardCount >= excessCards
                => " Deselect both the sideboard and considering list to fit.",
            _ => string.Empty,
        };

        if (!commanderResolved)
        {
            return $"No commander was identified. Add a Commander section and retry. Cut Lab supports at most {MaxPoolCards} non-commander cards.{advice}";
        }

        return $"This pool has {nonCommanderCardCount} non-commander cards — over Cut Lab's {MaxPoolCards} max. {counts.ToBreakdown()}.{advice}";
    }
}
