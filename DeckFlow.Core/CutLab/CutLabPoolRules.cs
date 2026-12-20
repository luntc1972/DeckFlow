namespace DeckFlow.Core.CutLab;

/// <summary>Host-neutral Cut Lab pool-size rule: how a pool is counted and which sizes are supported.</summary>
public static class CutLabPoolRules
{
    /// <summary>Minimum valid non-commander pool size accepted by Cut Lab (inclusive).</summary>
    public const int MinPoolCards = 101;

    /// <summary>Maximum valid non-commander pool size accepted by Cut Lab (inclusive).</summary>
    public const int MaxPoolCards = 150;

    /// <summary>Counts pool quantities per board, omitting every entry whose name matches a selected commander.</summary>
    /// <param name="entries">Pool entries as name, board, and quantity.</param>
    /// <param name="commanderNames">Selected commander names, compared case-insensitively across every board.</param>
    /// <returns>Board quantities; any board other than sideboard or maybeboard counts as mainboard.</returns>
    public static CutLabPoolCounts Count(
        IEnumerable<(string Name, string Board, int Quantity)> entries,
        IEnumerable<string> commanderNames)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(commanderNames);

        var excludedNames = commanderNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        int mainboardCount = 0;
        int sideboardCount = 0;
        int maybeboardCount = 0;
        foreach (var entry in entries)
        {
            if (excludedNames.Contains(entry.Name))
            {
                continue;
            }

            if (string.Equals(entry.Board, "sideboard", StringComparison.OrdinalIgnoreCase))
            {
                sideboardCount += entry.Quantity;
            }
            else if (string.Equals(entry.Board, "maybeboard", StringComparison.OrdinalIgnoreCase))
            {
                maybeboardCount += entry.Quantity;
            }
            else
            {
                mainboardCount += entry.Quantity;
            }
        }

        return new CutLabPoolCounts(mainboardCount, sideboardCount, maybeboardCount);
    }

    /// <summary>Reports whether a non-commander quantity lies within the inclusive supported range.</summary>
    /// <param name="nonCommanderCardCount">Quantity the caller chose to compare.</param>
    /// <returns><see langword="true"/> when the quantity is between <see cref="MinPoolCards"/> and <see cref="MaxPoolCards"/> inclusive.</returns>
    public static bool IsWithinBounds(int nonCommanderCardCount) =>
        IsAccepted(nonCommanderCardCount, validateMaximum: true);

    /// <summary>Reports whether a pool size is accepted, optionally deferring the upper bound until resolution is final.</summary>
    /// <param name="nonCommanderCardCount">Non-commander pool quantity to compare.</param>
    /// <param name="validateMaximum">Whether counts above <see cref="MaxPoolCards"/> are rejected.</param>
    /// <returns><see langword="false"/> when the count is below the minimum, or above the maximum while the maximum is validated.</returns>
    public static bool IsAccepted(int nonCommanderCardCount, bool validateMaximum) =>
        nonCommanderCardCount >= MinPoolCards && (!validateMaximum || nonCommanderCardCount <= MaxPoolCards);
}
