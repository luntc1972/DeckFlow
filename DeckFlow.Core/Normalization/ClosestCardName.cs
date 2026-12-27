namespace DeckFlow.Core.Normalization;

/// <summary>Suggests the closest card name from an ordered list of candidates.</summary>
public static class ClosestCardName
{
    /// <summary>Returns the first closest name within the edit distance limit, or null.</summary>
    public static string? Find(string name, IEnumerable<string> candidates)
    {
        string full = NormalizeFullName(name);
        int best = Math.Max(1, full.Length / 4) + 1;
        string? match = null;
        foreach (string candidate in candidates)
        {
            int distance = Math.Min(Distance(full, NormalizeFullName(candidate)),
                Distance(full, CardNormalizer.Normalize(candidate)));
            if (distance < best)
            {
                best = distance;
                match = candidate;
            }
        }

        return match;
    }

    // Preserve the back face before CardNormalizer applies its front-face convention.
    private static string NormalizeFullName(string name) => CardNormalizer.Normalize(
        name.Replace(" // ", " ", StringComparison.Ordinal).Replace(" / ", " ", StringComparison.Ordinal));

    private static int Distance(string source, string target)
    {
        var row = new int[target.Length + 1];
        for (int column = 0; column < row.Length; column++)
        {
            row[column] = column;
        }

        for (int i = 0; i < source.Length; i++)
        {
            int diagonal = row[0]++;
            for (int j = 0; j < target.Length; j++)
            {
                int above = row[j + 1];
                row[j + 1] = Math.Min(diagonal + (source[i] == target[j] ? 0 : 1),
                    1 + Math.Min(above, row[j]));
                diagonal = above;
            }
        }

        return row[^1];
    }
}
