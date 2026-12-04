using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Validation guards for Cut Lab deck-source length and oversized-pool card-count intake rules.</summary>
public static class CutLabPoolValidator
{
    /// <summary>Maximum allowed deck-input length before import is rejected.</summary>
    public const int MaxDeckSourceChars = 100_000;

    /// <summary>Minimum valid non-commander pool size accepted by Cut Lab.</summary>
    public const int MinTotalCards = 100;

    /// <summary>Maximum valid non-commander pool size accepted by Cut Lab.</summary>
    public const int MaxPoolCards = 150;

    /// <summary>Rejects oversized raw deck input before any deck loading or resolution work begins.</summary>
    /// <param name="deckSourceLength">Character count of the raw deck input.</param>
    public static void ValidateSourceLength(int deckSourceLength)
    {
        if (deckSourceLength > MaxDeckSourceChars)
        {
            throw new InvalidOperationException("That deck input is too large to import.");
        }
    }

    /// <summary>Requires at least 100 total cards and at most 150 non-commander cards.</summary>
    /// <param name="nonCommanderCardCount">Loaded non-commander pool card count, excluding the commander — the commander is the plus one.</param>
    /// <param name="boardCounts">Loaded per-board counts used for the breakdown display.</param>
    /// <param name="validateMaximum">Whether to reject counts above the maximum before resolution is final.</param>
    /// <param name="commanderCount">Number of commanders excluded from the pool count.</param>
    public static void ValidateCardCount(
        int nonCommanderCardCount,
        BoardCounts? boardCounts = null,
        bool validateMaximum = true,
        int commanderCount = 1)
    {
        if (nonCommanderCardCount + commanderCount < MinTotalCards)
        {
            throw new InvalidOperationException("This pool has fewer than 100 cards — Cut Lab needs at least 100 cards including your commander. Try Deck Sync or Deck Analysis instead.");
        }

        if (validateMaximum && nonCommanderCardCount > MaxPoolCards)
        {
            string breakdown = (boardCounts ?? new BoardCounts()).ToBreakdown();
            throw new InvalidOperationException(
                $"This pool has {nonCommanderCardCount} non-commander cards — over Cut Lab's 150 max. {breakdown}. Deselect the sideboard or considering list to fit.");
        }
    }
}
