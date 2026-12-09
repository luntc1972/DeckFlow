namespace DeckFlow.Core.Filtering;

/// <summary>
/// Combines commander color identities for card discovery.
/// </summary>
public static class CommanderColorIdentity
{
    /// <summary>
    /// Returns distinct colors in WUBRG order, or null if any commander identity is unknown
    /// or no commanders are provided.
    /// </summary>
    public static IReadOnlyList<string>? Union(IReadOnlyList<IReadOnlyList<string>?> commanderIdentities)
    {
        if (commanderIdentities.Count == 0 || commanderIdentities.Any(identity => identity is null))
        {
            return null;
        }

        var colors = commanderIdentities.SelectMany(identity => identity!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new[] { "W", "U", "B", "R", "G" }.Where(colors.Contains).ToArray();
    }
}
