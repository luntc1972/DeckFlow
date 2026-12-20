using System.Collections.Frozen;
using DeckFlow.Core.Integration;

namespace DeckFlow.Core.CutLab;

/// <summary>Classification inputs reused by Cut Lab structural findings.</summary>
/// <param name="AlmostIncludedCombos">Near-combo findings from Commander Spellbook.</param>
/// <param name="ComboDataAvailable">Whether combo lookup completed successfully.</param>
/// <param name="CategoryDataAvailable">Whether category lookup completed successfully.</param>
/// <param name="CategoriesByName">Category tags keyed by card name.</param>
/// <param name="CardComboMembership">Per-card combo membership keyed by normalized card name.</param>
public sealed record CutLabClassificationContext(
    IReadOnlyList<SpellbookAlmostCombo> AlmostIncludedCombos,
    bool ComboDataAvailable,
    bool CategoryDataAvailable,
    IReadOnlyDictionary<string, IReadOnlyList<string>> CategoriesByName,
    IReadOnlyDictionary<string, CutLabCardComboMembership> CardComboMembership)
{
    /// <summary>Normalized solo-commander staple names for infrastructure routing.</summary>
    public IReadOnlySet<string> StapleCardNames { get; init; } = FrozenSet<string>.Empty;
    /// <summary>Compatibility overload for callers that still provide name-only combo membership.</summary>
    /// <param name="almostIncludedCombos">Near-combo findings from Commander Spellbook.</param>
    /// <param name="comboDataAvailable">Whether combo lookup completed successfully.</param>
    /// <param name="categoryDataAvailable">Whether category lookup completed successfully.</param>
    /// <param name="categoriesByName">Category tags keyed by card name.</param>
    /// <param name="comboNames">Card names present in resolved included combos.</param>
    public CutLabClassificationContext(
        IReadOnlyList<SpellbookAlmostCombo> almostIncludedCombos,
        bool comboDataAvailable,
        bool categoryDataAvailable,
        IReadOnlyDictionary<string, IReadOnlyList<string>> categoriesByName,
        IReadOnlySet<string> comboNames)
        : this(
            almostIncludedCombos,
            comboDataAvailable,
            categoryDataAvailable,
            categoriesByName,
            BuildCompatibilityMembership(comboNames))
    {
    }

    private static IReadOnlyDictionary<string, CutLabCardComboMembership> BuildCompatibilityMembership(IReadOnlySet<string> comboNames)
    {
        ArgumentNullException.ThrowIfNull(comboNames);

        Dictionary<string, CutLabCardComboMembership> membership = new(CutLabCardNames.Comparer);
        foreach (string cardName in comboNames)
        {
            membership[CutLabCardNames.Normalize(cardName)] = new CutLabCardComboMembership([], []);
        }

        return membership;
    }
}
