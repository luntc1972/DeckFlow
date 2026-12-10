namespace DeckFlow.Core.Filtering;

/// <summary>
/// Combines commander color identities for card discovery.
/// </summary>
public static class CommanderColorIdentity
{
    /// <summary>
    /// Returns distinct colors in WUBRG order from resolved commander identities.
    /// </summary>
    public static IReadOnlyList<string> Union(IReadOnlyList<IReadOnlyList<string>> commanderIdentities)
    {
        var colors = commanderIdentities.SelectMany(identity => identity)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new[] { "W", "U", "B", "R", "G" }.Where(colors.Contains).ToArray();
    }
}
