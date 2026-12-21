namespace DeckFlow.Core.Manabase;

/// <summary>
/// Loads the committed cEDH land-baseline snapshot once and serves commander-name lookups from an
/// in-memory cache. Fail-open: a missing or corrupt file degrades to "no baseline", never an error.
/// </summary>
public interface ICedhLandBaselineProvider
{
    /// <summary>Warm-loads the baseline snapshot into memory, swallowing file/parse failures.</summary>
    void EnsureLoaded();

    /// <summary>Tries to resolve a baseline mean/sample size/standard deviation for one commander or one partner pair.</summary>
    bool TryGetBaseline(IReadOnlyList<string> commanderNames, out double mean, out int n, out double sd, out string? generated);
}
