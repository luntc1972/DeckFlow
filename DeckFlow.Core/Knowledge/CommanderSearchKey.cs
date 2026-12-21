using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Produces the only <c>commander_name_search_key</c> values and search prefixes.
/// </summary>
public static class CommanderSearchKey
{
    /// <summary>
    /// Normalizes a commander name for accent-insensitive prefix matching.
    /// </summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // Why: this accent fold runs in C# because SQLite's lower() folds ASCII only.
        var normalized = AccentFold.Fold(value);
        return normalized.Length == 0 ? null : normalized;
    }
}
