namespace DeckFlow.Core.Manabase;

/// <summary>
/// Loads the committed community-baseline snapshot once and serves per-bracket land lookups from an
/// in-memory cache. Fail-open: a missing or corrupt file degrades to "no baseline", never an error.
/// </summary>
public interface IManabaseBaselineProvider
{
    /// <summary>Warm-loads the baseline snapshot into memory, swallowing file/parse failures.</summary>
    void EnsureLoaded();

    /// <summary>Returns the loaded snapshot's bracket scale.</summary>
    ManabaseBaselineScale BracketScale { get; }

    /// <summary>Returns the bundled baseline row for a bracket, or null if absent/unavailable.</summary>
    /// <param name="bracket">Bracket row on the loaded snapshot's scale.</param>
    ManabaseBracketBaseline? TryGetBracketBaseline(int bracket);

    /// <summary>Returns the bundled per-commander baseline row, or null if absent/unavailable.</summary>
    /// <param name="commanderNames">1 (lone) or 2 (partner pair) commander names; other counts return null.</param>
    ManabaseCommanderBaseline? TryGetCommanderBaseline(IReadOnlyList<string> commanderNames);
}
