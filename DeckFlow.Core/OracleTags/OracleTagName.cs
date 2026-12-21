namespace DeckFlow.Core.OracleTags;

/// <summary>Formats oracle-tag labels for category suggestions.</summary>
public static class OracleTagName
{
    /// <summary>Replaces separators with spaces and capitalizes each word.</summary>
    public static string NormalizeTagName(string tag)
    {
        var text = tag.Replace('-', ' ').Replace('_', ' ').Trim();
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
    }
}
