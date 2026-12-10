namespace DeckFlow.Core.Exporting;

/// <summary>Combines the color identities of all commanders when every identity is known.</summary>
public static class CommanderIdentityUnion
{
    /// <summary>Returns the normalized union, or null when any identity is unknown or no commanders exist.</summary>
    public static IReadOnlySet<string>? From(IEnumerable<IReadOnlyList<string>?> identities)
    {
        ArgumentNullException.ThrowIfNull(identities);
        HashSet<string> union = new(StringComparer.Ordinal);
        bool hasCommander = false;
        foreach (IReadOnlyList<string>? identity in identities)
        {
            if (identity is null)
            {
                return null;
            }

            hasCommander = true;
            foreach (string color in identity)
            {
                union.Add(color.Trim().ToUpperInvariant());
            }
        }

        return hasCommander ? union : null;
    }
}
