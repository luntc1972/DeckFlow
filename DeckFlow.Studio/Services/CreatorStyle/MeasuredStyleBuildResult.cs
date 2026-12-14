using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;

namespace DeckFlow.Studio.Services.CreatorStyle;

/// <summary>
/// Detailed measured-style build result carrying the persisted profile together with the
/// derivation inputs an admin surface can report on.
/// </summary>
public sealed record MeasuredStyleBuildResult
{
    /// <summary>The persisted measured creator style profile.</summary>
    public required CreatorStyleProfile Profile { get; init; }

    /// <summary>
    /// Creator deck samples counted in the profile, with near-precon flags and unstripped entries.
    /// </summary>
    public required IReadOnlyList<CreatorDeckSample> Samples { get; init; }

    /// <summary>Deck IDs excluded from measurement by a skip, owner override, or automatic reason.</summary>
    public IReadOnlyList<string> ExcludedDeckIds { get; init; } = [];

    /// <summary>Resolved multi-bucket category map keyed by card name.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> CardCategories { get; init; }

    /// <summary>Global category baseline used to derive this build's lift metrics.</summary>
    public required GlobalCategoryBaseline Baseline { get; init; }
}
