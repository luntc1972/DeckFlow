namespace DeckFlow.Core.Knowledge;

/// <summary>Optional constraints for a batch category lookup.</summary>
/// <param name="MinimumObservationShare">Minimum share of the card's observations after card-type tags are removed.</param>
/// <param name="MaximumCategoriesPerCard">Maximum retained categories for each card.</param>
public sealed record CategoryLookupOptions(double MinimumObservationShare, int MaximumCategoriesPerCard)
{
    /// <summary>Minimum category-observation share required by Cut Lab.</summary>
    public const double CutLabMinimumObservationShare = 0.15;

    /// <summary>Maximum meaningful crowd tags Cut Lab retains per card.</summary>
    public const int CutLabMaximumCategoriesPerCard = 3;

    /// <summary>Minimum distinct deck count for an inferred board role.</summary>
    public int MinimumDistinctDecks { get; init; } = BoardRoleDefaults.MinimumDistinctDecks;

    /// <summary>Minimum share of board appearances for an inferred role.</summary>
    public double MinimumRoleShare { get; init; } = BoardRoleDefaults.MinimumRoleShare;

    /// <summary>Maximum inferred roles returned per card on a board.</summary>
    public int MaximumRolesPerCard { get; init; } = BoardRoleDefaults.MaximumRolesPerCard;

    /// <summary>Cut Lab's noise-reduction limits for crowd-sourced category tags.</summary>
    public static CategoryLookupOptions CutLabMeaningful { get; } = new(CutLabMinimumObservationShare, CutLabMaximumCategoriesPerCard);

    internal (bool InvalidMinimumDistinctDecks, bool InvalidMinimumRoleShare, bool InvalidMaximumRolesPerCard)
        ValidateBoardRoles(bool throwOnInvalid = true)
    {
        const int minimumDecks = 1;
        const int minimumRoles = 1;
        var invalidShare = !(MinimumRoleShare >= 0 && MinimumRoleShare <= 1);
        if (throwOnInvalid)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(MinimumDistinctDecks, minimumDecks, "options." + nameof(MinimumDistinctDecks));
            ArgumentOutOfRangeException.ThrowIfLessThan(MaximumRolesPerCard, minimumRoles, "options." + nameof(MaximumRolesPerCard));
            if (invalidShare)
            {
                throw new ArgumentOutOfRangeException(nameof(MinimumRoleShare));
            }
        }

        return (MinimumDistinctDecks < minimumDecks, invalidShare, MaximumRolesPerCard < minimumRoles);
    }
}
