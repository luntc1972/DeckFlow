using System.Collections.Frozen;

namespace DeckFlow.Core.Content;

/// <summary>Platform identifiers supported by creator profiles.</summary>
public static class CreatorPlatforms
{
    private static readonly IReadOnlySet<string> SupportedPlatforms =
        new[] { Archidekt, Moxfield }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Archidekt platform identifier.</summary>
    public const string Archidekt = "archidekt";

    /// <summary>The Moxfield platform identifier.</summary>
    public const string Moxfield = "moxfield";

    /// <summary>Gets the supported platform identifiers with case-insensitive lookup.</summary>
    public static IReadOnlySet<string> Supported => SupportedPlatforms;
}
