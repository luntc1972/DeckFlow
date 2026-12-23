namespace DeckFlow.Core.Knowledge;

/// <summary>Default board-role lookup thresholds for the repository and API. Cut Lab sets its own role share.</summary>
public static class BoardRoleDefaults
{
    /// <summary>Minimum number of distinct decks that must support a role.</summary>
    public const int MinimumDistinctDecks = 5;

    /// <summary>Minimum share of board appearances that must support a role.</summary>
    public const double MinimumRoleShare = 0.15;

    /// <summary>Maximum number of roles returned per card on a board.</summary>
    public const int MaximumRolesPerCard = 3;

    /// <summary>Options used by default for board-role lookups.</summary>
    // Why: Board-role lookups do not read these two category-lookup limits. Passing them preserves the record values callers previously received.
    public static CategoryLookupOptions Options { get; } = new(
        CategoryLookupOptions.CutLabMinimumObservationShare,
        CategoryLookupOptions.CutLabMaximumCategoriesPerCard);
}
