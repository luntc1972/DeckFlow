namespace DeckFlow.Core.Normalization;

/// <summary>
/// Provides normalized name aliases and search-result deduplication keys.
/// </summary>
public static class OracleIdentity
{
    /// <summary>
    /// Returns normalized aliases for the full name, split-name segments and supplied face names.
    /// </summary>
    public static IReadOnlySet<string> Aliases(string name, IEnumerable<string>? faceNames = null)
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal)
        {
            CardNormalizer.Normalize(name)
        };

        foreach (var segment in name.Split(" // ", StringSplitOptions.None))
        {
            aliases.Add(CardNormalizer.Normalize(segment));
        }

        if (faceNames is not null)
        {
            foreach (var faceName in faceNames)
            {
                aliases.Add(CardNormalizer.Normalize(faceName));
            }
        }

        return aliases;
    }

    /// <summary>
    /// Returns an Oracle ID key when available, otherwise a normalized full-name key.
    /// </summary>
    public static string DedupeKey(string? oracleId, string name)
    {
        return string.IsNullOrWhiteSpace(oracleId)
            ? "name:" + CardNormalizer.Normalize(name)
            : "oracle:" + oracleId;
    }
}
